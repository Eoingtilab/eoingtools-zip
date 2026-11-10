using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using EoingZip.Services;

namespace EoingZip.Services;

/// <summary>
/// 엔진 자체 시험.
/// 어댑터 경로가 실제로 목록 조회와 해제를 수행하는지 실행 환경에서 확인한다.
/// </summary>
internal static class EngineSelfTest
{
    public static string Run(string workDirectory)
    {
        var lines = new List<string>();

        try
        {
            Directory.CreateDirectory(workDirectory);

            var source = Path.Combine(workDirectory, "input");
            Directory.CreateDirectory(Path.Combine(source, "nested"));
            File.WriteAllText(Path.Combine(source, "plain.txt"), "EoingZip native engine test", new System.Text.UTF8Encoding(false));

            var unicodeName = new string(new[] { (char)0xD55C, (char)0xAE00 }) + " sample.txt";
            File.WriteAllText(Path.Combine(source, unicodeName), "unicode payload", new System.Text.UTF8Encoding(false));

            var bytes = new byte[4096];
            RandomNumberGenerator.Fill(bytes);
            File.WriteAllBytes(Path.Combine(source, "nested", "data.bin"), bytes);

            lines.Add("NATIVE_ENGINE_PRESENT=" + NativeEngine.IsAvailable);
            if (!NativeEngine.IsAvailable)
            {
                lines.Add("RESULT=FAILED_NO_NATIVE_ENGINE");
                return string.Join("\n", lines);
            }

            // 7z 컨테이너로 만든다. (네이티브 C API 어댑터는 7z 컨테이너를 담당한다)
            var zipPath = Path.Combine(workDirectory, "sample.7z");
            if (!CreateArchiveViaCli(zipPath, source, "7z", lines))
            {
                lines.Add("RESULT=FAILED_ARCHIVE_CREATE");
                return string.Join("\n", lines);
            }

            // 목록 조회
            var items = NativeEngine.ListItems(zipPath, out var listError);
            lines.Add("LIST_ERROR=" + listError);
            lines.Add("LIST_COUNT=" + items.Count);
            lines.Add("LIST_FILE_COUNT=" + items.Count(i => !i.IsDirectory));
            lines.Add("LIST_DIR_COUNT=" + items.Count(i => i.IsDirectory));
            foreach (var item in items)
                lines.Add($"ENTRY|{item.Path}|size={item.Size}|dir={item.IsDirectory}");

            lines.Add("UNICODE_NAME_READABLE=" + items.Any(i => i.Path.Contains((char)0xD55C)));

            // 해제
            var extractDir = Path.Combine(workDirectory, "extracted");
            var extractOk = NativeEngine.ExtractAll(zipPath, extractDir, out var extractError);
            lines.Add("EXTRACT_OK=" + extractOk);
            lines.Add("EXTRACT_ERROR=" + extractError);

            var originalFiles = Directory.GetFiles(source, "*", SearchOption.AllDirectories);
            var restoredFiles = Directory.Exists(extractDir)
                ? Directory.GetFiles(extractDir, "*", SearchOption.AllDirectories)
                : Array.Empty<string>();

            lines.Add("ORIGINAL_FILE_COUNT=" + originalFiles.Length);
            lines.Add("RESTORED_FILE_COUNT=" + restoredFiles.Length);

            var hashMatch = true;
            foreach (var original in originalFiles)
            {
                // The archive stores the source folder name ("input") as a
                // prefix, so the restored file sits under that folder inside
                // the extraction directory.
                var relative = Path.GetRelativePath(source, original);
                var restored = Path.Combine(extractDir, "input", relative);
                if (!File.Exists(restored))
                {
                    hashMatch = false;
                    lines.Add("MISSING|" + relative);
                    continue;
                }
                if (!HashEquals(original, restored))
                {
                    hashMatch = false;
                    lines.Add("HASH_MISMATCH|" + relative);
                }
            }
            lines.Add("HASH_MATCH=" + hashMatch);

            lines.Add("RESULT=" + (hashMatch && extractOk && items.Count > 0 ? "PASS" : "FAIL"));
        }
        catch (Exception ex)
        {
            lines.Add("EXCEPTION=" + ex.GetType().Name + ": " + ex.Message);
            lines.Add("RESULT=ERROR");
        }

        return string.Join("\n", lines);
    }

    /// <summary>
    /// 실제 해제를 수행하고 결과를 요약합니다. 경로 탈출·기존 파일 보호 검증에 사용합니다.
    /// </summary>
    public static string RunExtract(string archivePath, string destinationFolder)
    {
        var lines = new List<string>();

        try
        {
            var ok = NativeEngine.ExtractAll(archivePath, destinationFolder, out var error);
            lines.Add("EXTRACT_OK=" + ok);
            lines.Add("EXTRACT_ERROR=" + error);
            lines.Add("RESULT=" + (ok ? "PASS" : "FAIL"));
        }
        catch (Exception ex)
        {
            lines.Add("EXCEPTION=" + ex.GetType().Name + ": " + ex.Message);
            lines.Add("RESULT=ERROR");
        }

        return string.Join("\n", lines);
    }

    private static bool HashEquals(string a, string b)
    {
        using var sha = SHA256.Create();
        using var fa = File.OpenRead(a);
        using var fb = File.OpenRead(b);
        return sha.ComputeHash(fa).SequenceEqual(sha.ComputeHash(fb));
    }

    private static bool CreateArchiveViaCli(string archivePath, string sourceFolder, string format,
        List<string> lines)
    {
        var engine = Path.Combine(AppContext.BaseDirectory, "7z.exe");
        if (!File.Exists(engine))
        {
            lines.Add("CLI_ENGINE_MISSING=" + engine);
            return false;
        }

        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = engine,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8
        };

        psi.ArgumentList.Add("a");
        psi.ArgumentList.Add("-t" + format);
        psi.ArgumentList.Add(archivePath);
        psi.ArgumentList.Add(sourceFolder);
        psi.ArgumentList.Add("-y");
        psi.ArgumentList.Add("-sccUTF-8");

        using var process = System.Diagnostics.Process.Start(psi);
        if (process == null) return false;
        process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();

        if (process.ExitCode != 0)
        {
            lines.Add("CLI_CREATE_EXIT=" + process.ExitCode);
            return false;
        }

        return File.Exists(archivePath);
    }
}
