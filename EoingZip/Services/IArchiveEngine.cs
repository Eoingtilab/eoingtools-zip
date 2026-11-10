using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EoingZip.Models;

namespace EoingZip.Services;

/// <summary>
/// 압축 엔진 추상화 인터페이스.
/// 실제 구현은 7-Zip 등 검증된 엔진을 별도 모듈로 분리합니다.
/// EGG·ALZ 지원과 라이선스는 별도 검증 대상입니다.
/// </summary>
public interface IArchiveEngine
{
    Task<List<ArchiveItem>> ListArchiveAsync(string archivePath, string? password, CancellationToken ct);
    Task ExtractAsync(string archivePath, string destinationFolder, string? password,
        bool overwrite, CancellationToken ct, IProgress<ExtractProgress>? progress = null);
    Task CompressAsync(List<string> sourcePaths, string outputZipPath, string? password,
        CompressionLevel level, CancellationToken ct, IProgress<CompressProgress>? progress = null);
    Task<List<string>> SplitToIndependentZipsAsync(List<string> sourcePaths, string outputFolder,
        long maxSizeBytes, string? password, CancellationToken ct, IProgress<SplitProgress>? progress = null);
}

public enum CompressionLevel { Fast, Normal, Maximum }

public class ExtractProgress
{
    public string CurrentFile { get; set; } = string.Empty;
    public long ProcessedBytes { get; set; }
    public long TotalBytes { get; set; }
    public double Percentage => TotalBytes > 0 ? (double)ProcessedBytes / TotalBytes * 100 : 0;
}

public class CompressProgress
{
    public string CurrentFile { get; set; } = string.Empty;
    public long ProcessedBytes { get; set; }
    public long TotalBytes { get; set; }
    public double Percentage => TotalBytes > 0 ? (double)ProcessedBytes / TotalBytes * 100 : 0;
}

public class SplitProgress
{
    public string CurrentZip { get; set; } = string.Empty;
    public int CreatedCount { get; set; }
    public long ProcessedBytes { get; set; }
    public long TotalBytes { get; set; }
}
