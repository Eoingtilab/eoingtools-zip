using System;
using System.Collections.Generic;

namespace EoingZip;

/// <summary>
/// 탐색기 컨텍스트 메뉴가 전달한 요청.
/// 경로 목록은 요청 파일로 전달되므로 명령줄 길이 제한과 따옴표 문제가 없다.
/// </summary>
public sealed class ShellRequest
{
    public ShellRequest(string mode, IReadOnlyList<string> paths)
    {
        Mode = mode;
        Paths = paths;
    }

    /// <summary>
    /// "extract", "extract-here", "extract-smart", "extract-folder",
    /// "compress", "compress-zip", "compress-7z" 중 하나.
    /// </summary>
    public string Mode { get; }

    /// <summary>사용자가 선택한 항목 경로.</summary>
    public IReadOnlyList<string> Paths { get; }

    public bool IsExtract => Mode.StartsWith("extract", StringComparison.OrdinalIgnoreCase);
    public bool IsCompress => Mode.StartsWith("compress", StringComparison.OrdinalIgnoreCase);
    public bool IsImmediateExtractHere => string.Equals(Mode, "extract-here", StringComparison.OrdinalIgnoreCase);
    public bool IsImmediateExtractSmart => string.Equals(Mode, "extract-smart", StringComparison.OrdinalIgnoreCase);
    public bool IsImmediateExtractFolder => string.Equals(Mode, "extract-folder", StringComparison.OrdinalIgnoreCase);
    public bool IsImmediateCompressZip => string.Equals(Mode, "compress-zip", StringComparison.OrdinalIgnoreCase);
    public bool IsImmediateCompress7z => string.Equals(Mode, "compress-7z", StringComparison.OrdinalIgnoreCase);
}
