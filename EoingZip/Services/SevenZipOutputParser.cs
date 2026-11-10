using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace EoingZip.Services;

/// <summary>
/// 7-Zip CLI의 실제 출력 형식에 맞춘 파서.
/// 실측 기준(7-Zip 26.06 x64, -slt):
///   - 항목 블록은 "----------" 구분자로 나뉜다. 빈 줄 두 개로 나누면 안 된다.
///   - 디렉터리는 "Folder = +"와 "Attributes = D"가 함께 나온다.
///   - 암호가 걸린 ZIP은 헤더가 비암호화라 목록 자체는 성공하고 "Encrypted = +"로 표시된다.
///   - 손상 아카이브는 종료 코드 2와 "Is not archive" 문구가 함께 나온다.
/// </summary>
internal static class SevenZipOutputParser
{
    private const string EntrySeparator = "----------";

    /// <summary>
    /// -slt 출력을 항목 블록으로 나눕니다.
    /// </summary>
    public static IEnumerable<IReadOnlyDictionary<string, string>> ParseEntries(string standardOutput)
    {
        if (string.IsNullOrEmpty(standardOutput))
            yield break;

        var blocks = standardOutput.Split(new[] { EntrySeparator }, StringSplitOptions.None);

        foreach (var block in blocks)
        {
            var fields = ParseFields(block);
            if (!fields.TryGetValue("Path", out var path))
                continue;

            // 아카이브 자체의 메타데이터 블록(Path가 파일 경로이고 "Type"이 있음)은 항목이 아니다.
            if (fields.ContainsKey("Type") && !fields.ContainsKey("Folder") && !fields.ContainsKey("Attributes"))
                continue;

            yield return fields;
        }
    }

    /// <summary>
    /// "Key = Value" 형태의 필드를 읽습니다.
    /// </summary>
    public static Dictionary<string, string> ParseFields(string block)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var lines = block.Split('\n');

        foreach (var raw in lines)
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0)
                continue;

            var separator = line.IndexOf(" = ", StringComparison.Ordinal);
            if (separator <= 0)
                continue;

            var key = line.Substring(0, separator).Trim();
            var value = line.Substring(separator + 3).Trim();
            if (key.Length == 0)
                continue;

            fields[key] = value;
        }

        return fields;
    }

    public static bool IsDirectory(IReadOnlyDictionary<string, string> fields)
    {
        // Folder = + 와 Attributes = D를 모두 확인한다. 하나만 믿지 않는다.
        if (fields.TryGetValue("Folder", out var folder) &&
            folder.Trim().Equals("+", StringComparison.Ordinal))
            return true;

        if (fields.TryGetValue("Attributes", out var attributes))
        {
            foreach (var ch in attributes)
            {
                if (ch == 'D' || ch == 'd')
                    return true;
            }
        }

        return false;
    }

    public static bool IsEncrypted(IReadOnlyDictionary<string, string> fields)
    {
        if (fields.TryGetValue("Encrypted", out var encrypted))
            return encrypted.Trim().Equals("+", StringComparison.Ordinal);
        return false;
    }

    public static long ParseSize(IReadOnlyDictionary<string, string> fields, string key)
    {
        if (fields.TryGetValue(key, out var raw) &&
            long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            return value;
        return 0;
    }

    public static DateTime ParseModified(IReadOnlyDictionary<string, string> fields)
    {
        if (fields.TryGetValue("Modified", out var raw) &&
            DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var value))
            return value;
        return DateTime.MinValue;
    }

    /// <summary>
    /// 7-Zip 출력에서 오류 문구를 찾아 사용자Facing 원인으로 분류합니다.
    /// </summary>
    public static SevenZipFailure? ClassifyFailure(string standardOutput, string standardError, int exitCode)
    {
        var text = (standardOutput ?? string.Empty) + "\n" + (standardError ?? string.Empty);

        if (text.Contains("Is not archive", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Cannot open the file as", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Can't open as archive", StringComparison.OrdinalIgnoreCase))
            return new SevenZipFailure(SevenZipFailureKind.NotAnArchive, "이 파일은 지원하지 않거나 손상된 압축파일입니다.");

        if (text.Contains("Wrong password", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Data Error", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("CRC Failed", StringComparison.OrdinalIgnoreCase))
            return new SevenZipFailure(SevenZipFailureKind.WrongPasswordOrCorrupt, "암호가 올바르지 않거나 파일이 손상되었습니다.");

        if (text.Contains("Unexpected end of archive", StringComparison.OrdinalIgnoreCase))
            return new SevenZipFailure(SevenZipFailureKind.Truncated, "압축파일이 중간에서 잘려 있습니다. 다시 내려받으십시오.");

        if (text.Contains("There is no archive", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("not supported", StringComparison.OrdinalIgnoreCase))
            return new SevenZipFailure(SevenZipFailureKind.UnsupportedFormat, "이 형식은 현재 지원하지 않습니다.");

        if (text.Contains("There is no subdirectory", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("No files to process", StringComparison.OrdinalIgnoreCase))
            return new SevenZipFailure(SevenZipFailureKind.EmptySelection, "처리할 항목이 없습니다.");

        if (exitCode != 0)
            return new SevenZipFailure(SevenZipFailureKind.EngineError, "압축 엔진이 작업을 완료하지 못했습니다.");

        return null;
    }
}

internal enum SevenZipFailureKind
{
    None = 0,
    NotAnArchive,
    WrongPasswordOrCorrupt,
    Truncated,
    UnsupportedFormat,
    EmptySelection,
    EngineError
}

internal sealed class SevenZipFailure
{
    public SevenZipFailure(SevenZipFailureKind kind, string message)
    {
        Kind = kind;
        Message = message;
    }

    public SevenZipFailureKind Kind { get; }
    public string Message { get; }
}
