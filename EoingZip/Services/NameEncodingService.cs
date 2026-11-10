using System.Collections.Generic;

namespace EoingZip.Services;

/// <summary>
/// EZ-C03: 한글·일본어 파일명과 자모 분리 문제를 풀기 전에 확인.
/// 무조건 자동 변환 대신 결과 미리보기를 제공합니다.
/// </summary>
public class NameEncodingService
{
    public List<string> CandidateEncodings { get; } = new()
    {
        "UTF-8",
        "CP949",      // 한국어
        "Shift_JIS",  // 일본어
        "EUC-KR",
        "ISO-8859-1"
    };

    public EncodingCandidate Analyze(string rawName, byte[] rawBytes)
    {
        // 메타데이터와 실제 바이트를 이용한 판별이 우선
        // 추정이 약하면 자동 확정하지 않음
        return new EncodingCandidate
        {
            OriginalName = rawName,
            DetectedEncoding = "UTF-8", // placeholder
            SuggestedName = rawName,
            NeedsReview = false,
            Candidates = new List<string> { rawName }
        };
    }

    public bool HasCollisionAfterNormalization(List<string> names)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in names)
        {
            if (!seen.Add(n)) return true;
        }
        return false;
    }
}

public class EncodingCandidate
{
    public string OriginalName { get; set; } = string.Empty;
    public string DetectedEncoding { get; set; } = string.Empty;
    public string SuggestedName { get; set; } = string.Empty;
    public bool NeedsReview { get; set; }
    public List<string> Candidates { get; set; } = new();
}
