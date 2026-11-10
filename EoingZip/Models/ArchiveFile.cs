using System.Collections.Generic;

namespace EoingZip.Models;

/// <summary>
/// 압축 파일 자체의 메타 정보
/// </summary>
public class ArchiveFile
{
    public string FilePath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public long FileSize { get; set; }
    public string Format { get; set; } = string.Empty; // zip, 7z, rar 등
    public bool IsEncrypted { get; set; }
    public bool IsSplitArchive { get; set; } // 분할 압축 여부 (z01, zip 등)
    public List<string>? SplitParts { get; set; } // 분할 파일 경로 목록
    public List<ArchiveItem> Items { get; set; } = new();
    public bool RequiresPassword { get; set; }
    public bool PasswordCorrect { get; set; } = false;
}
