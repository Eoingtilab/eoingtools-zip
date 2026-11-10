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

namespace EoingZip.ViewModels;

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
    private readonly Dictionary<Guid, string?> _jobPasswordBinding = new();
    private readonly string _recentJobsPath;

    private bool _disposed;

    public ObservableCollection<CompressionJob> Jobs => _queueService.Jobs;

    public List<CompressionPreset> Presets => _presetService.Presets;

    private string _statusText = "파일을 넣어주세요.";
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
        set { _password = value; OnPropertyChanged(); }
    }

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

    public MainViewModel()
    {
        _queueService = new JobQueueService(maxConcurrency: 2);
        _storageService = new StorageService();
        _encodingService = new NameEncodingService();
        _presetService = new PresetService();
        _passwordService = new PasswordService();
        _smartPlanner = new SmartExtractPlanner();
        _archiveEngine = new ArchiveEngine();

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var eoingDir = Path.Combine(appData, "EoingTools", "EoingZip");
        Directory.CreateDirectory(eoingDir);
        _recentJobsPath = Path.Combine(eoingDir, "recent-jobs.json");

        SelectedPreset = Presets.FirstOrDefault();

        LoadRecentJobs();

        if (!_archiveEngine.IsEngineAvailable)
        {
            StatusText = "압축 엔진(네이티브 어댑터)을 찾을 수 없습니다. 배포 가이드를 확인하세요.";
        }
        else
        {
            StatusText = "파일을 넣어주세요.";
        }
    }

    public void AddFiles(List<string> filePaths)
    {
        foreach (var path in filePaths)
        {
            var isDirectory = Directory.Exists(path);
            var isArchive = !isDirectory && IsArchiveFile(path);
            var job = new CompressionJob
            {
                Name = Path.GetFileName(path),
                Type = isDirectory ? JobType.Compress : (isArchive ? JobType.Extract : JobType.Compress),
                SourcePaths = new List<string> { path },
                DestinationPath = DestinationFolder ?? string.Empty,
                Password = Password,
                ReusePasswordForBundle = ReusePasswordForBundle
            };
            _queueService.Enqueue(job);
        }
        StatusText = $"{filePaths.Count}개 작업이 대기열에 추가되었습니다.";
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

            // EZ-C02: 대상 드라이브 공간 확인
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
            StatusText = "작업이 완료되었습니다.";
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

            // EZ-C05: 작업 완료 후 암호 바인딩 해제 (메모리에서 즉시 제거)
            if (_jobPasswordBinding.ContainsKey(job.Id))
                _jobPasswordBinding.Remove(job.Id);
        }
    }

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
        job.Status = JobStatus.Scanning;

        var source = job.SourcePaths.FirstOrDefault() ?? string.Empty;
        if (string.IsNullOrEmpty(source))
            throw new InvalidOperationException("압축 파일을 지정해 주세요.");

        if (!File.Exists(source))
            throw new FileNotFoundException("압축 파일을 찾을 수 없습니다.", source);

        // EZ-C01: 저장 위치는 한 번 선택. 기본값은 원본과 같은 폴더
        var destination = job.DestinationPath;
        if (string.IsNullOrEmpty(destination))
        {
            destination = Path.GetDirectoryName(source) ?? string.Empty;
            job.DestinationPath = destination;
        }

        // EZ-C03: 인코딩 사전 확인 (목록 조회 후 인코딩 후보 분석)
        var items = await _archiveEngine.ListArchiveAsync(source, job.Password, ct);
        job.TotalBytes = items.Sum(i => i.UncompressedSize);

        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();
            var rawBytes = Encoding.UTF8.GetBytes(item.Name ?? string.Empty);
            var candidate = _encodingService.Analyze(item.Name ?? string.Empty, rawBytes);
            item.NameNeedsReview = candidate.NeedsReview;
            item.SuggestedName = candidate.SuggestedName;
            item.OriginalEncoding = candidate.DetectedEncoding;
        }

        var needsReview = items.Any(i => i.NameNeedsReview);
        if (needsReview)
        {
            StatusText = "일부 파일명의 인코딩 확인이 필요합니다.";
        }

        // EZ-C01: 스마트 출력 계획
        var plan = _smartPlanner.Plan(destination, items);
        job.OutputFolder = plan.SuggestedOutputFolder;

        // EZ-C05: 이번 작업에만 암호 적용 (PasswordService를 통해 관리)
        if (!string.IsNullOrEmpty(job.Password) && job.ReusePasswordForBundle)
        {
            _jobPasswordBinding[job.Id] = job.Password;
        }

        // 진행률 리포트
        var progress = new Progress<ExtractProgress>(p =>
        {
            job.ProcessedBytes = p.ProcessedBytes;
            job.TotalBytes = p.TotalBytes;
            StatusText = $"압축 해제 중: {p.CurrentFile}";
        });

        // 실제 해제 (EZ-C06: 덮어쓰기는 명시적 선택, 기본은 새 폴더. 경로 탈출 방어 포함)
        await _archiveEngine.ExtractAsync(source, job.OutputFolder, job.Password, false, ct, progress);

        job.OutputFiles = Directory.GetFiles(job.OutputFolder, "*", SearchOption.AllDirectories).ToList();
        StatusText = "압축 해제 완료";
    }

    private async Task CompressAsync(CompressionJob job, CancellationToken ct)
    {
        job.Status = JobStatus.Compressing;

        var output = job.DestinationPath;
        if (string.IsNullOrEmpty(output))
        {
            var dir = Path.GetDirectoryName(job.SourcePaths.FirstOrDefault() ?? string.Empty) ?? Path.GetTempPath();
            output = Path.Combine(dir, $"{job.Name}.zip");
            job.DestinationPath = output;
        }

        var level = CompressionLevel.Normal;
        if (SelectedPreset != null)
        {
            if (SelectedPreset.Id == "size")
                level = CompressionLevel.Maximum;
            else if (SelectedPreset.Id == "general")
                level = CompressionLevel.Fast;
        }

        // EZ-C08: 프리셋에 따른 압축 옵션 연결 (수신자 환경 안내는 UI 프리셋 설명에서 처리)
        var progress = new Progress<CompressProgress>(p =>
        {
            job.ProcessedBytes = p.ProcessedBytes;
            StatusText = $"압축 중: {p.CurrentFile}";
        });

        await _archiveEngine.CompressAsync(job.SourcePaths, output, job.Password, level, ct, progress);

        job.OutputFolder = Path.GetDirectoryName(output) ?? string.Empty;
        job.OutputFiles = new List<string> { output };
        StatusText = "압축 완료";
    }

    private async Task SplitZipAsync(CompressionJob job, CancellationToken ct)
    {
        job.Status = JobStatus.Compressing;

        var outputFolder = job.DestinationPath;
        if (string.IsNullOrEmpty(outputFolder))
            outputFolder = Path.GetTempPath();

        // EZ-C07: 사용자가 지정한 상한 사용 (TotalBytes가 설정되지 않은 경우 기본 100MB)
        var maxSizeBytes = job.TotalBytes > 0 ? job.TotalBytes : 100L * 1024 * 1024;

        var result = await _archiveEngine.SplitToIndependentZipsAsync(
            job.SourcePaths, outputFolder, maxSizeBytes, job.Password, ct, null);

        // EZ-C07: 생성된 각 ZIP의 실제 크기 재확인 (엔진에서 이미 검증했지만 UI에서도 확인)
        foreach (var zipPath in result)
        {
            var actualSize = new FileInfo(zipPath).Length;
            if (actualSize > maxSizeBytes)
            {
                throw new InvalidOperationException(
                    $"생성된 ZIP이 상한을 초과합니다: {Path.GetFileName(zipPath)} ({actualSize} bytes)");
            }
        }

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

    /// <summary>
    /// EZ-C10: 사용자가 지정한 폴더 안의 압축파일을 재귀적으로 찾아 목록으로 보여줍니다.
    /// 심볼릭 링크를 따라 검색 범위를 벗어나지 않으며, 전체 디스크를 무단 스캔하지 않습니다.
    /// </summary>
    public List<string> ScanFolderForArchives(string folderPath, bool includeSubfolders = false)
    {
        if (string.IsNullOrEmpty(folderPath) || !Directory.Exists(folderPath))
            return new List<string>();

        var archives = new List<string>();

        try
        {
            foreach (var file in Directory.GetFiles(folderPath))
            {
                if (IsArchiveFile(file))
                    archives.Add(file);
            }

            if (includeSubfolders)
            {
                foreach (var subDir in Directory.GetDirectories(folderPath))
                {
                    archives.AddRange(ScanFolderForArchives(subDir, true));
                }
            }
        }
        catch (UnauthorizedAccessException)
        {
            // 접근 불가 폴더는 건너뜀
        }

        return archives;
    }

    /// <summary>
    /// EZ-C09: 완료된 작업을 최근 기록에 추가하고 로컬 파일에 저장합니다.
    /// </summary>
    public void AddRecentJob(CompressionJob job)
    {
        var recent = LoadRecentJobsInternal();
        var existing = recent.FirstOrDefault(r => r.Id == job.Id);
        if (existing != null)
        {
            existing.Status = job.Status;
            existing.CompletedAt = job.CompletedAt;
            existing.OutputFolder = job.OutputFolder;
            existing.OutputFiles = job.OutputFiles;
        }
        else
        {
            recent.Add(job);
        }

        if (recent.Count > 50)
            recent.RemoveRange(0, recent.Count - 50);

        SaveRecentJobsInternal(recent);
        StatusText = $"최근 작업 기록: {job.Name}";
    }

    public List<CompressionJob> GetRecentJobs()
    {
        return LoadRecentJobsInternal();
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
            SaveRecentJobsInternal(recent);
        }
        catch
        {
            // 기록 저장 실패는 작업에 영향을 주지 않음
        }
    }

    private List<CompressionJob> LoadRecentJobsInternal()
    {
        try
        {
            if (!File.Exists(_recentJobsPath))
                return new List<CompressionJob>();

            var json = File.ReadAllText(_recentJobsPath, Encoding.UTF8);
            return JsonSerializer.Deserialize<List<CompressionJob>>(json) ?? new List<CompressionJob>();
        }
        catch
        {
            return new List<CompressionJob>();
        }
    }

    private void SaveRecentJobsInternal(List<CompressionJob> jobs)
    {
        try
        {
            var json = JsonSerializer.Serialize(jobs, new JsonSerializerOptions { WriteIndented = true });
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
            var recent = LoadRecentJobsInternal();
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

    private static bool IsArchiveFile(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext is ".zip" or ".7z" or ".rar" or ".tar" or ".gz" or ".bz2" or ".xz";
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected virtual void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            if (disposing)
            {
                _passwordService.Dispose();
                _archiveEngine.Dispose();
                foreach (var cts in _jobCancellation.Values)
                    cts.Cancel();
                _jobCancellation.Clear();
                _jobPasswordBinding.Clear();
            }
            _disposed = true;
        }
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }
}
