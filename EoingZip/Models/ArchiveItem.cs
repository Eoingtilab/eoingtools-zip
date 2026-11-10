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
}
