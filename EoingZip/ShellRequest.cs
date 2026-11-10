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

    /// <summary>"extract" 또는 "compress".</summary>
    public string Mode { get; }

    /// <summary>사용자가 선택한 항목 경로.</summary>
    public IReadOnlyList<string> Paths { get; }

    public bool IsExtract => string.Equals(Mode, "extract", System.StringComparison.OrdinalIgnoreCase);
    public bool IsCompress => string.Equals(Mode, "compress", System.StringComparison.OrdinalIgnoreCase);
}
