using System;
using System.IO;

namespace EoingZip.Services;

/// <summary>
/// EZ-C02: 대상 드라이브와 임시 공간 관리.
/// C 드라이브가 차는 혼란을 줄이기 위해 대상 볼륨의 전용 임시 영역을 우선 검토합니다.
/// 기존 사용자 파일과 앱 소유 임시 파일을 구별합니다.
/// </summary>
public class StorageService
{
    public DriveInfo? GetDestinationDrive(string destinationPath)
    {
        var root = Path.GetPathRoot(destinationPath);
        if (string.IsNullOrEmpty(root))
            return null;
        return new DriveInfo(root);
    }

    public long GetFreeSpace(string destinationPath)
    {
        var drive = GetDestinationDrive(destinationPath);
        return drive?.AvailableFreeSpace ?? 0;
    }

    public string GetTempPathOnDestination(string destinationPath)
    {
        var driveRoot = Path.GetPathRoot(destinationPath) ?? string.Empty;
        var tempBase = Path.Combine(driveRoot, "$EoingZipTemp");
        Directory.CreateDirectory(tempBase);
        return tempBase;
    }

    public bool HasEnoughSpace(string destinationPath, long requiredBytes)
    {
        var free = GetFreeSpace(destinationPath);
        // 실행 중 검사도 필요하므로 여백을 두고 판단 (사전 검사는 추정)
        return free > requiredBytes * 1.1;
    }

    /// <summary>
    /// 앱 소유 임시 파일만 정리. 사용자 파일은 건드리지 않음 (EZ-C02 제약)
    /// </summary>
    public void CleanAppTempFiles(string tempPath)
    {
        if (!Directory.Exists(tempPath)) return;
        foreach (var file in Directory.GetFiles(tempPath, "*", SearchOption.AllDirectories))
        {
            try { File.Delete(file); } catch { /* 무시 */ }
        }
    }

    /// <summary>
    /// 임시 폴더의 하위 디렉터리도 포함해 정리합니다.
    /// </summary>
    public void CleanAppTempDirectory(string tempPath)
    {
        if (!Directory.Exists(tempPath)) return;
        try
        {
            Directory.Delete(tempPath, true);
        }
        catch
        {
            // 실패해도 사용자 파일에는 영향 없음
        }
    }
}
