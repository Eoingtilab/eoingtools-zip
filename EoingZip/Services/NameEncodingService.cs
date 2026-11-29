using System;
using System.Collections.Generic;
using System.Text;

namespace EoingZip.Services;

/// <summary>
/// EZ-C03: 한글·일본어 파일명과 자모 분리 문제를 풀기 전에 확인.
/// 무조건 자동 변환 대신 결과 미리보기를 제공합니다.
/// </summary>
public class NameEncodingService
{
    static NameEncodingService()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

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
        if (string.IsNullOrEmpty(rawName))
        {
            return new EncodingCandidate
            {
                OriginalName = rawName,
                DetectedEncoding = "UTF-8",
                SuggestedName = rawName,
                NeedsReview = false,
                Candidates = new List<string>()
            };
        }

        // 이미 정상적인 한글/영문/일본어이고 깨짐 문자(\uFFFD, 제어문자, 모지바케 패턴)가 없는지 검사
        var hasReplacementChar = rawName.Contains('\uFFFD');
        var looksSuspicious = hasReplacementChar || LooksLikeMojibake(rawName);

        var candidates = new List<string> { rawName };
        var detected = "UTF-8";
        var suggested = rawName;

        if (rawBytes is { Length: > 0 })
        {
            if (IsValidUtf8(rawBytes) && !hasReplacementChar && !looksSuspicious)
            {
                return new EncodingCandidate
                {
                    OriginalName = rawName,
                    DetectedEncoding = "UTF-8",
                    SuggestedName = rawName,
                    NeedsReview = false,
                    Candidates = candidates
                };
            }

            // CP949 / Shift_JIS 후보 생성
            foreach (var codePage in new[] { 949, 932 })
            {
                try
                {
                    var enc = Encoding.GetEncoding(codePage);
                    var decoded = enc.GetString(rawBytes);
                    if (!string.IsNullOrWhiteSpace(decoded) && !decoded.Contains('\uFFFD') && !candidates.Contains(decoded))
                    {
                        candidates.Add(decoded);
                        if (detected == "UTF-8" && ContainsCjk(decoded))
                        {
                            detected = codePage == 949 ? "CP949" : "Shift_JIS";
                            suggested = decoded;
                        }
                    }
                }
                catch
                {
                    // 지원되지 않는 코드페이지는 건너뜀
                }
            }
        }

        // 문자열 자체가 Latin-1/CP1252로 잘못 디코딩된 경우 역변환 시도
        if (looksSuspicious)
        {
            try
            {
                var latinBytes = Encoding.Latin1.GetBytes(rawName);
                foreach (var codePage in new[] { 949, 932 })
                {
                    var enc = Encoding.GetEncoding(codePage);
                    var decoded = enc.GetString(latinBytes);
                    if (!string.IsNullOrWhiteSpace(decoded) && !decoded.Contains('\uFFFD') &&
                        ContainsCjk(decoded) && !candidates.Contains(decoded))
                    {
                        candidates.Add(decoded);
                        if (detected == "UTF-8")
                        {
                            detected = codePage == 949 ? "CP949" : "Shift_JIS";
                            suggested = decoded;
                        }
                    }
                }
            }
            catch
            {
                // 역변환 불가 시 무시
            }
        }

        return new EncodingCandidate
        {
            OriginalName = rawName,
            DetectedEncoding = detected,
            SuggestedName = suggested,
            NeedsReview = looksSuspicious || candidates.Count > 1,
            Candidates = candidates
        };
    }

    private static bool IsValidUtf8(byte[] bytes)
    {
        try
        {
            var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            _ = utf8.GetString(bytes);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool LooksLikeMojibake(string text)
    {
        int highLatinCount = 0;
        foreach (var ch in text)
        {
            if (ch >= 0x0080 && ch <= 0x00FF)
                highLatinCount++;
        }
        return highLatinCount >= 2;
    }

    private static bool ContainsCjk(string text)
    {
        foreach (var ch in text)
        {
            if ((ch >= 0xAC00 && ch <= 0xD7A3) || // 한글 완성형
                (ch >= 0x3040 && ch <= 0x30FF) || // 히라가나/가타카나
                (ch >= 0x4E00 && ch <= 0x9FFF))   // 한자
                return true;
        }
        return false;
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
