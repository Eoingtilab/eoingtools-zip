namespace EoingZip.Models;

/// <summary>
/// 압축 파일 내부의 단일 항목 정보
/// </summary>
public class ArchiveItem
{
    public string Name { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;

    /// <summary>화면 표시용 경로. FullPath와 동일하며, 내부 경로 검사에 쓰입니다.</summary>
    public string Path
    {
        get => FullPath;
        set => FullPath = value;
    }
    public long CompressedSize { get; set; }
    public long UncompressedSize { get; set; }
    public DateTime ModifiedTime { get; set; }
    public bool IsDirectory { get; set; }
    public bool IsEncrypted { get; set; }
    public string? OriginalEncoding { get; set; } // CP949, UTF-8 등 의심 인코딩
    public string? SuggestedName { get; set; } // 인코딩 후보 중 제안 이름
    public bool NameNeedsReview { get; set; } // 인코딩 불확실 표시 여부

    public string TypeBadge => IsDirectory ? "폴더" : (IsEncrypted ? "암호" : "파일");

    public string ShortExt
    {
        get
        {
            if (IsDirectory) return "DIR";
            var ext = System.IO.Path.GetExtension(FullPath).TrimStart('.').ToUpperInvariant();
            return string.IsNullOrEmpty(ext) ? "FILE" : (ext.Length > 4 ? ext[..4] : ext);
        }
    }

    public string DisplayName
    {
        get
        {
            var trimmed = FullPath.Replace('\\', '/').TrimEnd('/');
            var idx = trimmed.LastIndexOf('/');
            return idx >= 0 ? trimmed[(idx + 1)..] : trimmed;
        }
    }

    public string FormattedCompressedSize => IsDirectory ? "" : $"{CompressedSize:N0}";
    public string FormattedUncompressedSize => IsDirectory ? "" : $"{UncompressedSize:N0}";
    public string FormattedModifiedTime => ModifiedTime == DateTime.MinValue ? "-" : ModifiedTime.ToString("yyyy-MM-dd HH:mm");

    public string FormattedSize
    {
        get
        {
            if (IsDirectory) return "폴더";
            if (UncompressedSize < 1024) return $"{UncompressedSize} B";
            if (UncompressedSize < 1024 * 1024) return $"{UncompressedSize / 1024.0:F1} KB";
            if (UncompressedSize < 1024L * 1024 * 1024) return $"{UncompressedSize / (1024.0 * 1024.0):F1} MB";
            return $"{UncompressedSize / (1024.0 * 1024.0 * 1024.0):F2} GB";
        }
    }
}
