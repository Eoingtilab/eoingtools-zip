using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using EoingZip.Models;
using EoingZip.Services;
using Updater = NalaApps.Updater;

namespace EoingZip.ViewModels;

/// <summary>
/// 앱의 두 가지主要 작업 모드.
/// 반디집처럼 화면에서 지금 무엇을 하는지 명확하게 보여준다.
/// </summary>
public enum WorkMode
{
    /// <summary>압축파일을 열고 내용을 확인한 뒤 해제한다.</summary>
    OpenArchive,

    /// <summary>새 압축파일을 만든다.</summary>
    CreateArchive
}

public class MainViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly JobQueueService _queueService;
    private readonly StorageService _storageService;
    private readonly NameEncodingService _encodingService;
    private readonly PresetService _presetService;
    private readonly ArchiveEngine _archiveEngine;
    private readonly PasswordService _passwordService;
    private readonly SmartExtractPlanner _smartPlanner;

    private readonly Dictionary<Guid, CancellationTokenSource> _jobCancellation = new();
    private readonly string _recentJobsPath;

    private bool _disposed;

    public ObservableCollection<CompressionJob> Jobs => _queueService.Jobs;

    public List<CompressionPreset> Presets => _presetService.Presets;

    private WorkMode _mode = WorkMode.OpenArchive;
    public WorkMode Mode
    {
        get => _mode;
        set
        {
            if (_mode == value) return;
            _mode = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsOpenMode));
            OnPropertyChanged(nameof(IsCreateMode));
            OnPropertyChanged(nameof(ModeTitle));
            OnPropertyChanged(nameof(ModeDescription));
        }
    }

    public bool IsOpenMode => Mode == WorkMode.OpenArchive;
    public bool IsCreateMode => Mode == WorkMode.CreateArchive;

    public string ModeTitle => IsOpenMode ? "압축파일 열기" : "새로 압축하기";
    public string ModeDescription => IsOpenMode
        ? "압축파일을 열어 내용을 확인하고, 원하는 항목만 풀어냅니다."
        : "파일과 폴더를 골라 하나의 압축파일로 만듭니다.";

    /// <summary>열어 본 압축파일의 내부 항목 목록.</summary>
    public ObservableCollection<ArchiveItem> CurrentEntries { get; } = new();

    /// <summary>새로 압축할 대상 목록.</summary>
    public ObservableCollection<string> NewArchiveSources { get; } = new();

    /// <summary>현재 열린 압축파일 경로.</summary>
    private string? _currentArchivePath;
    public string? CurrentArchivePath
    {
        get => _currentArchivePath;
        set
        {
            _currentArchivePath = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasArchive));
            OnPropertyChanged(nameof(HasNoArchive));
        }
    }

    public bool HasArchive => !string.IsNullOrEmpty(CurrentArchivePath);
    public bool HasNoArchive => !HasArchive;
    public bool HasSources => NewArchiveSources.Count > 0;
    public bool HasNoSources => !HasSources;
    public string EngineStatusText => _archiveEngine.EngineDescription;

    public ObservableCollection<ArchiveTreeNode> ArchiveTreeNodes { get; } = new();

    public string ArchiveSummaryText
    {
        get
        {
            if (string.IsNullOrEmpty(CurrentArchivePath) || !File.Exists(CurrentArchivePath))
                return string.Empty;

            var fileCount = CurrentEntries.Count(e => !e.IsDirectory);
            var folderCount = CurrentEntries.Count(e => e.IsDirectory);
            var bytes = new FileInfo(CurrentArchivePath).Length;
            var sizeStr = bytes < 1024 * 1024
                ? $"{bytes / 1024.0:F1} KB"
                : $"{bytes / (1024.0 * 1024.0):F1} MB";

            return $"파일: {fileCount}, 폴더: {folderCount}, 압축 파일 크기: {sizeStr}";
        }
    }

    /// <summary>현재 압축파일 내부의 탐색 위치(폴더 경로).</summary>
    private string _currentFolder = string.Empty;
    public string CurrentFolder
    {
        get => _currentFolder;
        set
        {
            _currentFolder = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(VisibleEntries));
            OnPropertyChanged(nameof(CanNavigateUp));
        }
    }

    public bool CanNavigateUp => !string.IsNullOrEmpty(CurrentFolder);

    /// <summary>압축파일 내부 항목 검색어.</summary>
    private string _entryFilter = string.Empty;
    public string EntryFilter
    {
        get => _entryFilter;
        set { _entryFilter = value; OnPropertyChanged(); OnPropertyChanged(nameof(VisibleEntries)); }
    }

    /// <summary>현재 폴더 및 검색어를 반영한 표시 대상 항목.</summary>
    public IEnumerable<ArchiveItem> VisibleEntries
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(EntryFilter))
            {
                return CurrentEntries.Where(e =>
                    e.Path.Contains(EntryFilter, StringComparison.OrdinalIgnoreCase));
            }

            var prefix = string.IsNullOrEmpty(CurrentFolder)
                ? string.Empty
                : CurrentFolder.Replace('\\', '/').Trim('/') + "/";

            return CurrentEntries.Where(e =>
            {
                var norm = e.FullPath.Replace('\\', '/').Trim('/');
                if (string.IsNullOrEmpty(norm)) return false;

                if (string.IsNullOrEmpty(prefix))
                    return !norm.Contains('/');

                if (!norm.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return false;

                var rest = norm[prefix.Length..];
                return !string.IsNullOrEmpty(rest) && !rest.Contains('/');
            });
        }
    }

    private string _statusText = "압축파일을 열거나 새로 만들 대상을 추가하세요.";
    public string StatusText
    {
        get => _statusText;
        set { _statusText = value; OnPropertyChanged(); }
    }

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        set { _isBusy = value; OnPropertyChanged(); }
    }

    private CompressionPreset? _selectedPreset;
    public CompressionPreset? SelectedPreset
    {
        get => _selectedPreset;
        set
        {
            _selectedPreset = value;
            if (value != null)
            {
                NewArchiveFormat = string.Equals(value.Format, "7z", StringComparison.OrdinalIgnoreCase)
                    ? ArchiveFormat.SevenZip
                    : ArchiveFormat.Zip;
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsPresetSelected));
            OnPropertyChanged(nameof(SelectedPresetNote));
        }
    }

    public bool IsPresetSelected => SelectedPreset != null;

    public string? SelectedPresetNote => SelectedPreset?.Note;

    private string? _password;
    public string? Password
    {
        get => _password;
        set
        {
            _password = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasPassword));
            OnPropertyChanged(nameof(PasswordStatusText));
        }
    }

    public bool HasPassword => !string.IsNullOrEmpty(Password);
    public string PasswordStatusText => HasPassword ? "암호 설정됨" : "암호 없음";

    private bool _reusePasswordForBundle;
    public bool ReusePasswordForBundle
    {
        get => _reusePasswordForBundle;
        set { _reusePasswordForBundle = value; OnPropertyChanged(); }
    }

    private string? _destinationFolder;
    public string? DestinationFolder
    {
        get => _destinationFolder;
        set { _destinationFolder = value; OnPropertyChanged(); }
    }

    /// <summary>새 압축파일 이름(확장자 제외).</summary>
    private string _newArchiveName = "새 압축파일";
    public string NewArchiveName
    {
        get => _newArchiveName;
        set { _newArchiveName = value; OnPropertyChanged(); }
    }

    /// <summary>새 압축파일 형식.</summary>
    private ArchiveFormat _newArchiveFormat = ArchiveFormat.Zip;
    public ArchiveFormat NewArchiveFormat
    {
        get => _newArchiveFormat;
        set { _newArchiveFormat = value; OnPropertyChanged(); }
    }

    /// <summary>압축 수준.</summary>
    private CompressionLevel _compressionLevel = CompressionLevel.Normal;
    public CompressionLevel CompressionLevel
    {
        get => _compressionLevel;
        set { _compressionLevel = value; OnPropertyChanged(); }
    }

    /// <summary>분할 상한(바이트). 0이면 분할하지 않는다.</summary>
    private long _splitSizeLimit;
    public long SplitSizeLimit
    {
        get => _splitSizeLimit;
        set { _splitSizeLimit = value; OnPropertyChanged(); }
    }

    /// <summary>해제 목적지 정책.</summary>
    private ExtractTarget _extractTarget = ExtractTarget.Smart;
    public ExtractTarget ExtractTarget
    {
        get => _extractTarget;
        set { _extractTarget = value; OnPropertyChanged(); }
    }

    /// <summary>업데이트 확인 결과 상태.</summary>
    private string _updateStateText = "아직 확인하지 않음";
    public string UpdateStateText
    {
        get => _updateStateText;
        set { _updateStateText = value; OnPropertyChanged(); }
    }

    private string _currentVersionText = string.Empty;
    public string CurrentVersionText
    {
        get => _currentVersionText;
        set { _currentVersionText = value; OnPropertyChanged(); }
    }

    private string _latestVersionText = string.Empty;
    public string LatestVersionText
    {
        get => _latestVersionText;
        set { _latestVersionText = value; OnPropertyChanged(); }
    }

    private string _updateMessage = string.Empty;
    public string UpdateMessage
    {
        get => _updateMessage;
        set { _updateMessage = value; OnPropertyChanged(); }
    }

    private bool _isUpdateBusy;
    public bool IsUpdateBusy
    {
        get => _isUpdateBusy;
        set { _isUpdateBusy = value; OnPropertyChanged(); }
    }

    private string? _preparedUpdatePath;
    public string? PreparedUpdatePath
    {
        get => _preparedUpdatePath;
        set
        {
            _preparedUpdatePath = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasPreparedUpdate));
        }
    }

    public bool HasPreparedUpdate => !string.IsNullOrEmpty(PreparedUpdatePath) && File.Exists(PreparedUpdatePath);

    private readonly UpdateService _updateService;

    /// <summary>업데이트를 확인합니다. 오프라인이어도 압축·해제에는 영향이 없습니다.</summary>
    public async Task CheckForUpdateAsync(CancellationToken ct)
    {
        IsUpdateBusy = true;
        UpdateMessage = "업데이트를 확인하는 중...";
        try
        {
            var result = await _updateService.CheckAsync(ct);
            if (!string.IsNullOrWhiteSpace(result.CurrentVersionText))
                CurrentVersionText = result.CurrentVersionText;

            if (result.Failed)
            {
                UpdateStateText = "확인 실패";
                UpdateMessage = result.Reason;
                LatestVersionText = "-";
                return;
            }

            if (!result.Available)
            {
                UpdateStateText = "최신 버전";
                LatestVersionText = result.CurrentVersionText;
                UpdateMessage = result.Reason switch
                {
                    "already_current" => "설치된 버전이 최신입니다.",
                    "manifest_older" => "게시된 버전이 현재보다 낮습니다.",
                    "channel_mismatch" => "채널이 다릅니다.",
                    "product_mismatch" => "다른 제품의 매니페스트입니다.",
                    _ => "새 버전이 없습니다."
                };
                return;
            }

            UpdateStateText = "새 버전 있음";
            LatestVersionText = result.Manifest?.Version ?? "-";
            UpdateMessage = "다운로드와 검증을 진행합니다.";
            await PrepareUpdateAsync(result.Manifest!, ct);
        }
        finally
        {
            IsUpdateBusy = false;
        }
    }

    private async Task PrepareUpdateAsync(Updater.UpdateManifest manifest, CancellationToken ct)
    {
        try
        {
            var prepared = await _updateService.PrepareAsync(manifest, ct);
            if (prepared.Prepared)
            {
                PreparedUpdatePath = prepared.PackagePath;
                UpdateMessage = "다운로드와 검증을 완료했습니다. '업데이트 설치'를 누르면 적용됩니다.";
            }
        }
        catch (Exception ex)
        {
            UpdateMessage = $"업데이트 준비에 실패했습니다: {ex.Message}";
        }
    }

    public bool ApplyPreparedUpdate()
    {
        if (!HasPreparedUpdate || string.IsNullOrEmpty(PreparedUpdatePath))
            return false;

        Process.Start(new ProcessStartInfo
        {
            FileName = PreparedUpdatePath,
            UseShellExecute = true
        });
        return true;
    }

    public void OpenLatestResultFolder()
    {
        var latest = Jobs.LastOrDefault(j => !string.IsNullOrEmpty(j.OutputFolder) && Directory.Exists(j.OutputFolder));
        if (latest != null)
        {
            OpenResultFolder(latest);
            return;
        }
        if (!string.IsNullOrEmpty(DestinationFolder) && Directory.Exists(DestinationFolder))
        {
            Process.Start(new ProcessStartInfo { FileName = DestinationFolder, UseShellExecute = true });
            return;
        }
        StatusText = "열 수 있는 최근 결과 폴더가 없습니다.";
    }

    public void ClearCompletedJobs()
    {
        var toRemove = Jobs.Where(j => j.Status == JobStatus.Completed || j.Status == JobStatus.Failed).ToList();
        foreach (var j in toRemove)
            Jobs.Remove(j);
        SaveRecentJobs();
        StatusText = "완료된 작업 기록을 비웠습니다.";
    }

    public MainViewModel()
    {
        _queueService = new JobQueueService(maxConcurrency: 2);
        _storageService = new StorageService();
        _encodingService = new NameEncodingService();
        _presetService = new PresetService();
        _archiveEngine = new ArchiveEngine();
        _passwordService = new PasswordService();
        _smartPlanner = new SmartExtractPlanner();

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var eoingDir = Path.Combine(appData, "EoingTools", "EoingZip");
        Directory.CreateDirectory(eoingDir);
        _recentJobsPath = Path.Combine(eoingDir, "recent-jobs.json");

        _updateService = new UpdateService(new System.Net.Http.HttpClient(), eoingDir);
        CurrentVersionText = _updateService.CurrentVersion;

        SelectedPreset = Presets.FirstOrDefault();
        LoadRecentJobs();

        StatusText = _archiveEngine.IsEngineAvailable
            ? "압축파일을 열거나 새로 만들 대상을 추가하세요."
            : "압축 엔진(네이티브 어댑터)을 찾을 수 없습니다. 배포 가이드를 확인하세요.";
    }

    // ------------------------------------------------------------------
    // 압축파일 열기
    // ------------------------------------------------------------------

    /// <summary>압축파일을 열어 내부 항목을 표시합니다.</summary>
    public async Task OpenArchiveAsync(string archivePath, CancellationToken ct)
    {
        CurrentArchivePath = archivePath;
        CurrentFolder = string.Empty;
        EntryFilter = string.Empty;
        CurrentEntries.Clear();

        try
        {
            var items = await _archiveEngine.ListArchiveAsync(archivePath, Password, ct);

            foreach (var item in items)
            {
                var candidate = _encodingService.Analyze(item.Name ?? string.Empty, Encoding.UTF8.GetBytes(item.Name ?? string.Empty));
                item.NameNeedsReview = candidate.NeedsReview;
                item.SuggestedName = candidate.SuggestedName;
                CurrentEntries.Add(item);
            }

            BuildArchiveTree();
            OnPropertyChanged(nameof(ArchiveSummaryText));
            StatusText = $"{CurrentEntries.Count}개 항목을 불러왔습니다.";
        }
        catch (UnauthorizedAccessException)
        {
            StatusText = "암호가 올바르지 않습니다. 암호를 다시 입력해 주세요.";
            throw;
        }
        catch (Exception ex)
        {
            StatusText = $"압축파일을 열지 못했습니다: {ex.Message}";
            throw;
        }
        finally
        {
            OnPropertyChanged(nameof(VisibleEntries));
        }
    }

    /// <summary>현재 폴더 기준의 표시 항목을 다시 계산합니다.</summary>
    public void RefreshVisibleEntries()
    {
        OnPropertyChanged(nameof(VisibleEntries));
    }

    public void NavigateUpFolder()
    {
        if (string.IsNullOrEmpty(CurrentFolder)) return;
        var norm = CurrentFolder.Replace('\\', '/').Trim('/');
        var idx = norm.LastIndexOf('/');
        CurrentFolder = idx > 0 ? norm[..idx] : string.Empty;
    }

    public async Task AddToCurrentArchiveAsync(IReadOnlyList<string> paths, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(CurrentArchivePath) || paths.Count == 0) return;

        IsBusy = true;
        StatusText = "압축파일에 항목을 추가하는 중...";
        try
        {
            await _archiveEngine.AddToArchiveAsync(CurrentArchivePath, paths, Password, CompressionLevel, ct);
            var prevFolder = CurrentFolder;
            await OpenArchiveAsync(CurrentArchivePath, ct);
            CurrentFolder = prevFolder;
            StatusText = $"{paths.Count}개 항목을 압축파일에 추가했습니다.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task DeleteFromCurrentArchiveAsync(IReadOnlyList<string> entryPaths, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(CurrentArchivePath) || entryPaths.Count == 0) return;

        IsBusy = true;
        StatusText = "압축파일에서 선택한 항목을 삭제하는 중...";
        try
        {
            await _archiveEngine.DeleteFromArchiveAsync(CurrentArchivePath, entryPaths, Password, ct);
            var prevFolder = CurrentFolder;
            await OpenArchiveAsync(CurrentArchivePath, ct);
            CurrentFolder = prevFolder;
            StatusText = $"{entryPaths.Count}개 항목을 삭제했습니다.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ExtractSelectedEntriesAsync(IReadOnlyList<string> entryPaths, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(CurrentArchivePath) || entryPaths.Count == 0) return;

        var destination = ResolveExtractDestination();
        IsBusy = true;
        StatusText = $"선택한 {entryPaths.Count}개 항목을 푸는 중...";
        try
        {
            await _archiveEngine.ExtractSelectionAsync(
                CurrentArchivePath, destination, entryPaths, Password, false, ct,
                new Progress<ExtractProgress>(p => StatusText = $"압축 해제 중: {p.CurrentFile}"));

            var job = new CompressionJob
            {
                Name = $"{Path.GetFileName(CurrentArchivePath)} (선택 {entryPaths.Count}개)",
                Type = JobType.Extract,
                SourcePaths = new List<string> { CurrentArchivePath },
                DestinationPath = destination,
                OutputFolder = destination,
                Status = JobStatus.Completed,
                CompletedAt = DateTime.Now
            };
            _queueService.Enqueue(job);
            SaveRecentJobs();
            StatusText = $"선택한 {entryPaths.Count}개 항목 압축 해제 완료";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task<string?> ExtractSingleForPreviewAsync(ArchiveItem item, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(CurrentArchivePath) || item.IsDirectory) return null;

        var previewRoot = Path.Combine(Path.GetTempPath(), "EoingZipPreview", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(previewRoot);

        IsBusy = true;
        StatusText = $"열기 준비 중: {item.DisplayName}";
        try
        {
            await _archiveEngine.ExtractSelectionAsync(
                CurrentArchivePath, previewRoot, new[] { item.FullPath }, Password, true, ct, null);

            var expected = Services.SevenZipLibrary.ResolveSafePath(previewRoot, item.FullPath);
            if (expected != null && File.Exists(expected))
            {
                StatusText = $"열기 완료: {item.DisplayName}";
                return expected;
            }
            return Directory.GetFiles(previewRoot, "*", SearchOption.AllDirectories).FirstOrDefault();
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void ClearCurrentArchive()
    {
        CurrentArchivePath = null;
        CurrentFolder = string.Empty;
        EntryFilter = string.Empty;
        CurrentEntries.Clear();
        ArchiveTreeNodes.Clear();
        OnPropertyChanged(nameof(VisibleEntries));
        OnPropertyChanged(nameof(ArchiveSummaryText));
        StatusText = "압축파일을 열거나 새로 만들 대상을 추가하세요.";
    }

    private void BuildArchiveTree()
    {
        ArchiveTreeNodes.Clear();
        if (string.IsNullOrEmpty(CurrentArchivePath)) return;

        var root = new ArchiveTreeNode
        {
            Name = Path.GetFileName(CurrentArchivePath),
            FolderPath = string.Empty,
            IsExpanded = true
        };

        var folderSet = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in CurrentEntries)
        {
            var norm = entry.FullPath.Replace('\\', '/').Trim('/');
            if (string.IsNullOrEmpty(norm)) continue;

            if (entry.IsDirectory)
            {
                folderSet.Add(norm);
            }
            else
            {
                var slash = norm.LastIndexOf('/');
                if (slash > 0)
                {
                    var dir = norm[..slash];
                    var parts = dir.Split('/');
                    var acc = string.Empty;
                    foreach (var p in parts)
                    {
                        acc = string.IsNullOrEmpty(acc) ? p : $"{acc}/{p}";
                        folderSet.Add(acc);
                    }
                }
            }
        }

        var map = new Dictionary<string, ArchiveTreeNode>(StringComparer.OrdinalIgnoreCase)
        {
            [string.Empty] = root
        };

        foreach (var folder in folderSet)
        {
            var slash = folder.LastIndexOf('/');
            var parentPath = slash > 0 ? folder[..slash] : string.Empty;
            var name = slash > 0 ? folder[(slash + 1)..] : folder;
            var node = new ArchiveTreeNode { Name = name, FolderPath = folder };
            map[folder] = node;
            if (map.TryGetValue(parentPath, out var parentNode))
                parentNode.Children.Add(node);
            else
                root.Children.Add(node);
        }

        ArchiveTreeNodes.Add(root);
    }

    public async Task<(bool Ok, string Error)> TestCurrentArchiveAsync(CancellationToken ct)
    {
        if (string.IsNullOrEmpty(CurrentArchivePath))
            return (false, "검사할 압축파일을 먼저 열어 주세요.");

        IsBusy = true;
        StatusText = "무결성 검사 중...";
        try
        {
            var result = await _archiveEngine.TestIntegrityAsync(CurrentArchivePath, Password, ct);
            StatusText = result.Ok
                ? "무결성 검사 통과: 손상된 항목이 없습니다."
                : $"무결성 검사 실패: {result.Error}";
            return result;
        }
        finally
        {
            IsBusy = false;
        }
    }

    // ------------------------------------------------------------------
    // 새로 압축하기
    // ------------------------------------------------------------------

    public void AddNewArchiveSources(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            if (NewArchiveSources.Contains(path)) continue;
            NewArchiveSources.Add(path);
        }
        OnPropertyChanged(nameof(HasSources));
        OnPropertyChanged(nameof(HasNoSources));
        StatusText = $"{NewArchiveSources.Count}개 항목으로 새 압축파일을 만듭니다.";
    }

    public void RemoveNewArchiveSource(string path)
    {
        NewArchiveSources.Remove(path);
        OnPropertyChanged(nameof(HasSources));
        OnPropertyChanged(nameof(HasNoSources));
        StatusText = $"{NewArchiveSources.Count}개 항목으로 새 압축파일을 만듭니다.";
    }

    public void ClearNewArchiveSources()
    {
        NewArchiveSources.Clear();
        OnPropertyChanged(nameof(HasSources));
        OnPropertyChanged(nameof(HasNoSources));
        StatusText = "압축할 대상 목록을 비웠습니다.";
    }

    // ------------------------------------------------------------------
    // 실행
    // ------------------------------------------------------------------

    public async Task ExecuteOpenArchiveAsync(CancellationToken ct)
    {
        if (string.IsNullOrEmpty(CurrentArchivePath))
        {
            StatusText = "열어 볼 압축파일을 먼저 선택하세요.";
            return;
        }

        var destination = ResolveExtractDestination();
        var job = new CompressionJob
        {
            Name = Path.GetFileName(CurrentArchivePath),
            Type = JobType.Extract,
            SourcePaths = new List<string> { CurrentArchivePath },
            DestinationPath = destination,
            Password = Password,
            ReusePasswordForBundle = ReusePasswordForBundle
        };

        _queueService.Enqueue(job);
        await ExecuteJobAsync(job, ct);
    }

    private string ResolveExtractDestination()
    {
        var baseFolder = !string.IsNullOrEmpty(DestinationFolder)
            ? DestinationFolder!
            : Path.GetDirectoryName(CurrentArchivePath ?? string.Empty) ?? string.Empty;

        var archiveName = Path.GetFileNameWithoutExtension(CurrentArchivePath ?? "archive");

        return ExtractTarget switch
        {
            ExtractTarget.Smart => ResolveSmartDestination(baseFolder, archiveName),
            ExtractTarget.Here => baseFolder,
            ExtractTarget.FolderNamed => Path.Combine(baseFolder, archiveName),
            _ => baseFolder
        };
    }

    private string ResolveSmartDestination(string baseFolder, string archiveName)
    {
        var topLevelNames = CurrentEntries
            .Select(e => e.FullPath.Replace('\\', '/').Trim('/'))
            .Where(p => !string.IsNullOrEmpty(p))
            .Select(p =>
            {
                var idx = p.IndexOf('/');
                return idx >= 0 ? p[..idx] : p;
            })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(2)
            .ToList();

        // 최상위 항목이 단일 폴더(또는 단일 항목)이면 바로 풀고, 여러 개면 새 폴더를 만들어 푼다.
        return topLevelNames.Count <= 1
            ? baseFolder
            : Path.Combine(baseFolder, archiveName);
    }

    public async Task ExecuteCreateArchiveAsync(CancellationToken ct)
    {
        if (NewArchiveSources.Count == 0)
        {
            StatusText = "압축할 파일을 먼저 추가하세요.";
            return;
        }

        var folder = string.IsNullOrEmpty(DestinationFolder)
            ? Path.GetDirectoryName(NewArchiveSources[0]) ?? Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
            : DestinationFolder!;

        if (SplitSizeLimit > 0 && NewArchiveFormat == ArchiveFormat.Zip)
        {
            var splitJob = new CompressionJob
            {
                Name = $"{(string.IsNullOrWhiteSpace(NewArchiveName) ? "나눠담기" : NewArchiveName.Trim())} (분할 ZIP)",
                Type = JobType.SplitZip,
                SourcePaths = NewArchiveSources.ToList(),
                DestinationPath = folder,
                Password = Password,
                ReusePasswordForBundle = ReusePasswordForBundle
            };

            _queueService.Enqueue(splitJob);
            await ExecuteJobAsync(splitJob, ct);
            return;
        }

        var extension = NewArchiveFormat == ArchiveFormat.SevenZip ? "7z" : "zip";
        var safeName = string.IsNullOrWhiteSpace(NewArchiveName) ? "새 압축파일" : NewArchiveName.Trim();
        var outputPath = Path.Combine(folder, $"{safeName}.{extension}");

        var job = new CompressionJob
        {
            Name = $"{safeName}.{extension}",
            Type = JobType.Compress,
            SourcePaths = NewArchiveSources.ToList(),
            DestinationPath = outputPath,
            Password = Password,
            ReusePasswordForBundle = ReusePasswordForBundle
        };

        _queueService.Enqueue(job);
        await ExecuteJobAsync(job, ct);
    }

    public async Task ExecuteJobAsync(CompressionJob job, CancellationToken ct)
    {
        if (_jobCancellation.ContainsKey(job.Id))
            _jobCancellation[job.Id].Cancel();
        _jobCancellation[job.Id] = CancellationTokenSource.CreateLinkedTokenSource(ct);

        var linkedCt = _jobCancellation[job.Id].Token;

        try
        {
            job.Status = JobStatus.Scanning;
            IsBusy = true;

            if (!string.IsNullOrEmpty(job.DestinationPath))
            {
                var free = _storageService.GetFreeSpace(job.DestinationPath);
                if (free == 0)
                {
                    job.Status = JobStatus.Failed;
                    job.ErrorMessage = "대상 드라이브를 확인할 수 없습니다.";
                    job.ErrorActionHint = "다른 위치 선택";
                    StatusText = "대상 드라이브를 확인할 수 없습니다.";
                    SaveRecentJobs();
                    return;
                }
            }

            if (job.Type == JobType.Extract)
            {
                await ExtractAsync(job, linkedCt);
            }
            else if (job.Type == JobType.Compress)
            {
                await CompressAsync(job, linkedCt);
            }
            else if (job.Type == JobType.SplitZip)
            {
                await SplitZipAsync(job, linkedCt);
            }

            job.Status = JobStatus.Completed;
            job.CompletedAt = DateTime.Now;
            job.OutputFolder = job.OutputFolder ?? string.Empty;
            SaveRecentJobs();
            StatusText = $"{job.Name} 작업을 완료했습니다.";
        }
        catch (OperationCanceledException)
        {
            job.Status = JobStatus.Failed;
            job.IsCancelled = true;
            job.ErrorMessage = "작업이 취소되었습니다.";
            job.ErrorActionHint = "다음 작업 진행";
            StatusText = "작업이 취소되었습니다.";
            SaveRecentJobs();
        }
        catch (UnauthorizedAccessException)
        {
            job.Status = JobStatus.Failed;
            job.ErrorMessage = "암호가 올바르지 않습니다.";
            job.ErrorActionHint = "다시 입력";
            StatusText = "암호 오류: 다시 입력해 주세요.";
            SaveRecentJobs();
        }
        catch (InvalidOperationException ex)
        {
            job.Status = JobStatus.Failed;
            job.ErrorMessage = ex.Message;
            job.ErrorActionHint = GetActionHint(ex.Message);
            StatusText = $"오류: {ex.Message}";
            SaveRecentJobs();
        }
        catch (Exception ex)
        {
            job.Status = JobStatus.Failed;
            job.ErrorMessage = ex.Message;
            job.ErrorActionHint = "다음 작업 진행";
            StatusText = $"예기치 않은 오류: {ex.Message}";
            SaveRecentJobs();
        }
        finally
        {
            IsBusy = Jobs.Any(j => j.Status == JobStatus.Pending || j.Status == JobStatus.Scanning ||
                                  j.Status == JobStatus.Extracting || j.Status == JobStatus.Compressing);
            if (_jobCancellation.ContainsKey(job.Id))
                _jobCancellation.Remove(job.Id);

            if (_jobPasswordBinding.Remove(job.Id))
            {
                // 작업이 끝나면 암호 참조를 끊는다.
            }
        }
    }

    private readonly Dictionary<Guid, string?> _jobPasswordBinding = new();

    private static string GetActionHint(string message)
    {
        if (message.Contains("공간", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("space", StringComparison.OrdinalIgnoreCase))
            return "다른 위치 선택";
        if (message.Contains("암호", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("password", StringComparison.OrdinalIgnoreCase))
            return "다시 입력";
        if (message.Contains("엔진", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("7z", StringComparison.OrdinalIgnoreCase))
            return "압축 엔진 확인";
        if (message.Contains("위험한 경로", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("경로 탈출", StringComparison.OrdinalIgnoreCase))
            return "다른 압축 파일 사용";
        return "다음 작업 진행";
    }

    private async Task ExtractAsync(CompressionJob job, CancellationToken ct)
    {
        job.Status = JobStatus.Extracting;

        var source = job.SourcePaths.FirstOrDefault() ?? string.Empty;
        var destination = job.DestinationPath;

        var progress = new Progress<ExtractProgress>(p =>
        {
            job.ProcessedBytes = p.ProcessedBytes;
            job.TotalBytes = p.TotalBytes;
            StatusText = $"압축 해제 중: {p.CurrentFile}";
        });

        await _archiveEngine.ExtractAsync(source, destination, job.Password, false, ct, progress);

        job.OutputFolder = destination;
        job.OutputFiles = Directory.Exists(destination)
            ? Directory.GetFiles(destination, "*", SearchOption.AllDirectories).ToList()
            : new List<string>();
    }

    private async Task CompressAsync(CompressionJob job, CancellationToken ct)
    {
        job.Status = JobStatus.Compressing;

        var progress = new Progress<CompressProgress>(p =>
        {
            job.ProcessedBytes = p.ProcessedBytes;
            StatusText = $"압축 중: {p.CurrentFile}";
        });

        await _archiveEngine.CompressAsync(job.SourcePaths, job.DestinationPath, job.Password,
            CompressionLevel, ct, progress);

        job.OutputFolder = Path.GetDirectoryName(job.DestinationPath) ?? string.Empty;
        job.OutputFiles = new List<string> { job.DestinationPath };
    }

    private async Task SplitZipAsync(CompressionJob job, CancellationToken ct)
    {
        job.Status = JobStatus.Compressing;

        var outputFolder = job.DestinationPath;
        if (string.IsNullOrEmpty(outputFolder))
            outputFolder = Path.GetDirectoryName(job.SourcePaths.FirstOrDefault() ?? string.Empty)
                           ?? Path.GetTempPath();

        var maxSizeBytes = SplitSizeLimit > 0 ? SplitSizeLimit : 100L * 1024 * 1024;

        var result = await _archiveEngine.SplitToIndependentZipsAsync(
            job.SourcePaths, outputFolder, maxSizeBytes, job.Password, ct, null);

        job.OutputFiles = result;
        job.OutputFolder = outputFolder;
        StatusText = $"독립 ZIP {result.Count}개 생성 완료";
    }

    public void CancelJob(Guid jobId)
    {
        if (_jobCancellation.TryGetValue(jobId, out var cts))
            cts.Cancel();
        _queueService.CancelJob(jobId);
        SaveRecentJobs();
    }

    public void RetryJob(Guid jobId)
    {
        _queueService.RetryFailed(jobId);
        SaveRecentJobs();
    }

    public void OpenResultFolder(CompressionJob job)
    {
        if (string.IsNullOrEmpty(job.OutputFolder) || !Directory.Exists(job.OutputFolder))
        {
            StatusText = "결과 폴더를 찾을 수 없습니다.";
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = job.OutputFolder,
                UseShellExecute = true
            });
            StatusText = "결과 폴더를 열었습니다.";
        }
        catch (Exception ex)
        {
            StatusText = $"폴더 열기 실패: {ex.Message}";
        }
    }

    public void CopyResultPath(CompressionJob job)
    {
        if (string.IsNullOrEmpty(job.OutputFolder))
        {
            StatusText = "복사할 경로가 없습니다.";
            return;
        }
        try
        {
            Clipboard.SetText(job.OutputFolder);
            StatusText = "경로를 클립보드에 복사했습니다.";
        }
        catch (Exception ex)
        {
            StatusText = $"복사 실패: {ex.Message}";
        }
    }

    private void SaveRecentJobs()
    {
        try
        {
            var recent = Jobs.Where(j => j.Status == JobStatus.Completed || j.Status == JobStatus.Failed).ToList();
            var json = JsonSerializer.Serialize(recent, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_recentJobsPath, json, Encoding.UTF8);
        }
        catch
        {
            // 기록 저장 실패는 작업에 영향을 주지 않음
        }
    }

    private void LoadRecentJobs()
    {
        try
        {
            if (!File.Exists(_recentJobsPath)) return;
            var json = File.ReadAllText(_recentJobsPath, Encoding.UTF8);
            var recent = JsonSerializer.Deserialize<List<CompressionJob>>(json) ?? new List<CompressionJob>();
            foreach (var job in recent)
            {
                _queueService.Enqueue(job);
            }
        }
        catch
        {
            // 기록 로드 실패는 작업에 영향을 주지 않음
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public void Dispose()
    {
        if (_disposed) return;
        _passwordService.Dispose();
        _archiveEngine.Dispose();
        foreach (var cts in _jobCancellation.Values)
            cts.Cancel();
        _jobCancellation.Clear();
        _disposed = true;
        GC.SuppressFinalize(this);
    }
}

/// <summary>새 압축파일의 형식.</summary>
public enum ArchiveFormat
{
    Zip,
    SevenZip
}

/// <summary>해제 목적지 정책.</summary>
public enum ExtractTarget
{
    /// <summary>내용에 따라 자동으로 정한다.</summary>
    Smart,

    /// <summary>현재 폴더에 풀어��니다.</summary>
    Here,

    /// <summary>압축파일 이름의 폴더를 만들어 그 안에 풉니다.</summary>
    FolderNamed,

    /// <summary>지정한 위치에 풀어냅니다.</summary>
    Other
}

public class ArchiveTreeNode
{
    public string Name { get; set; } = string.Empty;
    public string FolderPath { get; set; } = string.Empty;
    public bool IsExpanded { get; set; }
    public ObservableCollection<ArchiveTreeNode> Children { get; } = new();
}
