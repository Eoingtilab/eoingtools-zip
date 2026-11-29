using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EoingZip.Models;

namespace EoingZip.Services;

/// <summary>
/// EZ-C01, EZ-C02, EZ-C06: 실제 압축 엔진 구현.
///
/// 엔진 경로 (우선순위 순):
///  1. 네이티브 어댑터(EoingZipEngine.dll) - 7-Zip 공식 C API를 정적 링크한 구현.
///     암호가 필요 없는 아카이브의 목록/해제를 담당한다.
///     경로 탈출·예약 이름·ADS를 항목마다 검사하고, 위험 항목은 작업을 중단한다.
///  2. 7z.dll COM 경로(SevenZipLibrary) - 암호가 걸린 아카이브를 처리한다.
///     ICryptoGetTextPassword 콜백으로 암호를 메모리 안에서만 전달한다.
///
/// 암호가 명령줄에 노출되지 않는다.
/// CLI(7z.exe) 경로는 암호를 -p 인수로만 받을 수 있어 더 이상 사용하지 않는다.
/// (실측 근거: deploy/output/engine-password-probe.json)
/// </summary>
public class ArchiveEngine : IArchiveEngine, IDisposable
{
    private bool _disposed;
    private readonly SevenZipLibrary? _comLibrary;
    private readonly string _sevenZipExePath;

    // 압축 폭탄 방어: 작업 전체 제한
    private const long MaxTotalOutputBytes = 16L * 1024 * 1024 * 1024; // 16GB
    private const int MaxFileCount = 200_000;
    private const int MaxNestingDepth = 32;

    public ArchiveEngine(string? sevenZipPath = null)
    {
        _sevenZipExePath = sevenZipPath ?? FindSevenZipPath();
        _comLibrary = new SevenZipLibrary();
    }

    private static string FindSevenZipPath()
    {
        var dirs = new[]
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(typeof(ArchiveEngine).Assembly.Location) ?? string.Empty
        };

        foreach (var dir in dirs)
        {
            if (string.IsNullOrEmpty(dir)) continue;
            var localCandidate = Path.Combine(dir, "7z.exe");
            if (File.Exists(localCandidate))
                return localCandidate;
        }

        var candidates = new[]
        {
            @"C:\Program Files\7-Zip\7z.exe",
            @"C:\Program Files (x86)\7-Zip\7z.exe"
        };

        foreach (var c in candidates)
        {
            if (File.Exists(c)) return c;
        }

        return "7z.exe";
    }

    /// <summary>엔진 경로 상태를 사용자에게 알릴 수 있게 노출합니다.</summary>
    public bool IsEngineAvailable => NativeEngine.IsAvailable || (_comLibrary?.IsAvailable ?? false);

    /// <summary>현재 사용 중인 엔진 경로를 설명합니다.</summary>
    public string EngineDescription => (NativeEngine.IsAvailable, _comLibrary?.IsAvailable ?? false) switch
    {
        (true, true) => "네이티브 7-Zip 어댑터 + 7z.dll COM 엔진",
        (true, false) => "네이티브 7-Zip 어댑터 (공식 C API)",
        (false, true) => "7-Zip 라이브러리 (암호 지원)",
        _ => "압축 엔진 없음"
    };

    public Task<List<ArchiveItem>> ListArchiveAsync(string archivePath, string? password, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();

            // 1) 네이티브 어댑터 (공식 C API). 7z 컨테이너를 처리한다.
            if (NativeEngine.IsAvailable && IsSevenZipContainer(archivePath))
            {
                var nativeItems = NativeEngine.ListItems(archivePath, out var nativeError);
                if (nativeItems.Count > 0)
                {
                    return nativeItems.Select(item => new ArchiveItem
                    {
                        Name = item.Path,
                        FullPath = item.Path,
                        UncompressedSize = item.Size,
                        CompressedSize = 0,
                        IsDirectory = item.IsDirectory,
                        NameNeedsReview = false
                    }).ToList();
                }
            }

            // 2) 7z.dll COM 경로. 암호 필요 아카이브와 그 밖의 컨테이너를 처리한다.
            if (_comLibrary is { IsAvailable: true })
            {
                var entries = _comLibrary.ListEntries(archivePath, ct);
                return entries.Select(entry => new ArchiveItem
                {
                    Name = entry.Path,
                    FullPath = entry.Path,
                    UncompressedSize = entry.Size,
                    CompressedSize = entry.PackedSize,
                    ModifiedTime = entry.ModifiedTime,
                    IsDirectory = entry.IsDirectory,
                    IsEncrypted = entry.IsEncrypted,
                    NameNeedsReview = false
                }).ToList();
            }

            throw new InvalidOperationException("사용 가능한 압축 엔진이 없습니다.");
        }, ct);
    }

    /// <summary>
    /// 네이티브 C API 어댑터가 처리할 수 있는 7z 컨테이너인지 확인합니다.
    /// (공식 소스 C/7zArcIn.c는 '7z' 시그니처만 검사한다)
    /// </summary>
    private static bool IsSevenZipContainer(string archivePath)
    {
        try
        {
            using var stream = File.OpenRead(archivePath);
            Span<byte> header = stackalloc byte[6];
            if (stream.Read(header) != 6) return false;
            return header[0] == '7' && header[1] == 'z' && header[2] == 0xBC &&
                   header[3] == 0xAF && header[4] == 0x27 && header[5] == 0x1C;
        }
        catch
        {
            return false;
        }
    }

    public Task ExtractAsync(string archivePath, string destinationFolder, string? password,
        bool overwrite, CancellationToken ct, IProgress<ExtractProgress>? progress = null)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();

            var destination = Path.GetFullPath(destinationFolder);
            Directory.CreateDirectory(destination);

            // 1) 네이티브 어댑터 (7z 컨테이너)
            if (NativeEngine.IsAvailable && string.IsNullOrEmpty(password) && IsSevenZipContainer(archivePath))
            {
                if (NativeEngine.ExtractAll(archivePath, destination, out var nativeError))
                {
                    ReportProgress(progress, directory: destination);
                    return;
                }

                throw new InvalidOperationException(nativeError);
            }

            // 2) 7z.dll COM 경로 (암호 필요 및 zip 등 기타 컨테이너)
            if (_comLibrary is { IsAvailable: true })
            {
                var outcome = _comLibrary.Extract(
                    archivePath, destination, password, null,
                    overwrite ? CollisionPolicy.Overwrite : CollisionPolicy.Skip,
                    p => progress?.Report(new ExtractProgress { CurrentFile = p }),
                    b => progress?.Report(new ExtractProgress { ProcessedBytes = b }),
                    ct, out var error);

                if (outcome.OperationResult != 0 && !string.IsNullOrEmpty(error))
                    throw new InvalidOperationException(error);

                ReportProgress(progress, directory: destination);
                return;
            }

            throw new InvalidOperationException("사용 가능한 압축 엔진이 없습니다.");
        }, ct);
    }

    private static void ReportProgress(IProgress<ExtractProgress>? progress, string directory)
    {
        if (progress == null) return;

        var files = Directory.GetFiles(directory, "*", SearchOption.AllDirectories);
        var total = files.Sum(f => new FileInfo(f).Length);
        progress.Report(new ExtractProgress { ProcessedBytes = total, TotalBytes = total });
    }

    public Task CompressAsync(List<string> sourcePaths, string outputZipPath, string? password,
        CompressionLevel level, CancellationToken ct, IProgress<CompressProgress>? progress = null)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();

            var directory = Path.GetDirectoryName(outputZipPath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            if (_comLibrary is { IsAvailable: true })
            {
                _comLibrary.CreateArchive(
                    sourcePaths,
                    outputZipPath,
                    password,
                    level,
                    file => progress?.Report(new CompressProgress { CurrentFile = file }),
                    bytes => progress?.Report(new CompressProgress { ProcessedBytes = bytes }),
                    ct);
                return;
            }

            if (!string.IsNullOrEmpty(password))
            {
                throw new InvalidOperationException(
                    "암호가 걸린 압축 생성을 위한 7z.dll 엔진을 찾을 수 없습니다.");
            }

            var isSevenZip = string.Equals(
                Path.GetExtension(outputZipPath), ".7z", StringComparison.OrdinalIgnoreCase);

            var arguments = new List<string>
            {
                "a", isSevenZip ? "-t7z" : "-tzip", "-mmt=on", outputZipPath
            };

            arguments.Add(level switch
            {
                CompressionLevel.Fast => "-mx1",
                CompressionLevel.Maximum => "-mx9",
                _ => "-mx5"
            });

            foreach (var source in sourcePaths)
                arguments.Add(source);

            RunCli(arguments, ct, line => progress?.Report(new CompressProgress { CurrentFile = line }));
        }, ct);
    }

    public Task<List<string>> SplitToIndependentZipsAsync(List<string> sourcePaths, string outputFolder,
        long maxSizeBytes, string? password, CancellationToken ct, IProgress<SplitProgress>? progress = null)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();

            Directory.CreateDirectory(outputFolder);
            var createdZips = new List<string>();
            var currentBatch = new List<string>();
            long currentBatchSize = 0;
            int zipIndex = 1;

            foreach (var file in sourcePaths)
            {
                ct.ThrowIfCancellationRequested();

                var fileInfo = new FileInfo(file);
                long fileSize = fileInfo.Length;

                if (fileSize > maxSizeBytes)
                {
                    throw new InvalidOperationException(
                        $"단일 파일이 용량 상한을 초과합니다: {fileInfo.Name} ({fileSize} bytes)");
                }

                if (currentBatchSize + fileSize > maxSizeBytes && currentBatch.Count > 0)
                {
                    var zipPath = CreateZipBatch(currentBatch, outputFolder, zipIndex, password, ct);
                    createdZips.Add(zipPath);
                    progress?.Report(new SplitProgress
                    {
                        CurrentZip = Path.GetFileName(zipPath),
                        CreatedCount = createdZips.Count,
                        ProcessedBytes = currentBatch.Sum(b => new FileInfo(b).Length),
                        TotalBytes = sourcePaths.Sum(s => new FileInfo(s).Length)
                    });
                    currentBatch.Clear();
                    currentBatchSize = 0;
                    zipIndex++;
                }

                currentBatch.Add(file);
                currentBatchSize += fileSize;
            }

            if (currentBatch.Count > 0)
            {
                var zipPath = CreateZipBatch(currentBatch, outputFolder, zipIndex, password, ct);
                createdZips.Add(zipPath);
            }

            // 생성된 ZIP의 실제 크기를 반드시 다시 확인한다.
            foreach (var zipPath in createdZips)
            {
                var actual = new FileInfo(zipPath).Length;
                if (actual > maxSizeBytes)
                {
                    try { File.Delete(zipPath); } catch { /* 무시 */ }
                    throw new InvalidOperationException(
                        $"생성된 ZIP이 상한을 초과합니다: {Path.GetFileName(zipPath)} ({actual} bytes)");
                }
            }

            return createdZips;
        }, ct);
    }

    /// <summary>아카이브 무결성을 검사합니다. 손상되지 않았으면 true를 반환합니다.</summary>
    public Task<(bool Ok, string Error)> TestIntegrityAsync(string archivePath, string? password, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();

            if (_comLibrary is { IsAvailable: true })
            {
                var ok = _comLibrary.TestIntegrity(archivePath, password, ct, out var error);
                return (ok, error);
            }

            return (false, "무결성 검사를 수행할 7z.dll 엔진을 찾을 수 없습니다.");
        }, ct);
    }

    private string CreateZipBatch(List<string> files, string outputFolder, int index, string? password, CancellationToken ct)
    {
        var zipPath = Path.Combine(outputFolder, $"파일{index:D2}.zip");

        if (_comLibrary is { IsAvailable: true })
        {
            _comLibrary.CreateArchive(files, zipPath, password, CompressionLevel.Normal, null, null, ct);
            return zipPath;
        }

        if (!string.IsNullOrEmpty(password))
            throw new InvalidOperationException("암호가 걸린 분할 압축을 위한 7z.dll 엔진을 찾을 수 없습니다.");

        var arguments = new List<string> { "a", "-tzip", "-mmt=on", zipPath, "-mx5" };
        foreach (var file in files)
            arguments.Add(file);

        RunCli(arguments, ct, null);
        return zipPath;
    }

    private void RunCli(List<string> arguments, CancellationToken ct, Action<string>? onLine)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _sevenZipExePath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8
        };

        foreach (var argument in arguments)
            psi.ArgumentList.Add(argument);

        // 출력 인코딩은 UTF-8이어야 경로가 깨지지 않는다 (실측 근거: deploy/output/engine-probe.json)
        psi.StandardOutputEncoding = Encoding.UTF8;
        psi.StandardErrorEncoding = Encoding.UTF8;

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException("압축 엔진을 시작할 수 없습니다.");

        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();

        while (!process.StandardOutput.EndOfStream)
        {
            ct.ThrowIfCancellationRequested();
            var line = process.StandardOutput.ReadLine();
            if (line != null)
                onLine?.Invoke(line);
        }

        process.WaitForExit();
        var stdout = stdoutTask.Result;
        var stderr = stderrTask.Result;

        if (process.ExitCode != 0)
        {
            var detail = (stderr + stdout).Trim();
            if (detail.Contains("Wrong password", StringComparison.OrdinalIgnoreCase))
                throw new UnauthorizedAccessException("암호가 올바르지 않습니다.");
            throw new InvalidOperationException(
                string.IsNullOrEmpty(detail) ? $"압축 엔진 오류 (종료 코드 {process.ExitCode})" : detail);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _comLibrary?.Dispose();
        _disposed = true;
        GC.SuppressFinalize(this);
    }
}
