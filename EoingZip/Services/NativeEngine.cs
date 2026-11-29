using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace EoingZip.Services;

/// <summary>
/// 네이티브 어댑터(EoingZipEngine.dll) P/Invoke 바인딩.
///
/// 이 어댑터는 7-Zip 공식 대응 소스의 C API를 정적 링크해 만든 것이므로
/// 7z.dll의 export 구조에 의존하지 않는다.
///   native\EoingZipEngine\EoingZipEngine.cpp
///   native\EoingZipEngine\build-native.bat
///
/// 암호는 이 어댑터 안에서만 다뤄지며, 외부에는 전달되지 않는다.
/// 암호가 걸린 아카이브는 SevenZipLibrary(7z.dll COM 경로)에서 처리한다.
/// </summary>
internal static class NativeEngine
{
    private const string LibraryName = "EoingZipEngine.dll";

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int EoingZipList([MarshalAs(UnmanagedType.LPWStr)] string archivePath,
                                          out IntPtr outJson);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int EoingZipExtractAll([MarshalAs(UnmanagedType.LPWStr)] string archivePath,
                                                 [MarshalAs(UnmanagedType.LPWStr)] string destPath,
                                                 out IntPtr outJson);

    public static bool IsAvailable
    {
        get
        {
            try
            {
                if (File.Exists(Path.Combine(AppContext.BaseDirectory, LibraryName)))
                    return true;
                var asmDir = Path.GetDirectoryName(typeof(NativeEngine).Assembly.Location);
                return !string.IsNullOrEmpty(asmDir) && File.Exists(Path.Combine(asmDir, LibraryName));
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>아카이브 항목 목록을 읽습니다.</summary>
    public static List<NativeArchiveItem> ListItems(string archivePath, out string error)
    {
        error = string.Empty;
        var items = new List<NativeArchiveItem>();

        IntPtr jsonPtr;
        int code;
        try
        {
            code = EoingZipList(archivePath, out jsonPtr);
        }
        catch (Exception ex)
        {
            error = "압축 엔진을 호출하지 못했습니다: " + ex.Message;
            return items;
        }

        if (jsonPtr == IntPtr.Zero)
        {
            error = code switch
            {
                2 => "이 파일은 압축파일로 열 수 없습니다.",
                3 => "메모리가 부족합니다.",
                _ => $"압축 엔진 오류 (코드 {code})"
            };
            return items;
        }

        try
        {
            var json = Marshal.PtrToStringAnsi(jsonPtr) ?? string.Empty;

            // The native C API adapter implements the 7z container only
            // (official source C/7zArcIn.c checks the '7z' signature).
            // Other containers use the 7z.dll COM path.
            if (json.StartsWith("SZ_AR_EX_OPEN_FAILED", StringComparison.Ordinal))
            {
                error = json;
                return items;
            }

            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            if (root.TryGetProperty("numFiles", out var numFiles))
                items.Capacity = numFiles.GetInt32();

            if (root.TryGetProperty("items", out var array))
            {
                foreach (var element in array.EnumerateArray())
                {
                    var item = new NativeArchiveItem
                    {
                        Path = element.TryGetProperty("path", out var path) ? path.GetString() ?? string.Empty : string.Empty,
                        Size = element.TryGetProperty("size", out var size) ? (long)size.GetUInt64() : 0,
                        IsDirectory = element.TryGetProperty("dir", out var dir) && dir.GetBoolean()
                    };
                    items.Add(item);
                }
            }
        }
        catch (Exception ex)
        {
            error = "압축 엔진 응답을 해석하지 못했습니다: " + ex.Message;
        }
        finally
        {
            Marshal.FreeHGlobal(jsonPtr);
        }

        return items;
    }

    /// <summary>아카이브 전체를 해제합니다.</summary>
    public static bool ExtractAll(string archivePath, string destinationFolder, out string error)
    {
        error = string.Empty;

        IntPtr jsonPtr;
        int code;
        try
        {
            code = EoingZipExtractAll(archivePath, destinationFolder, out jsonPtr);
        }
        catch (Exception ex)
        {
            error = "압축 엔진을 호출하지 못했습니다: " + ex.Message;
            return false;
        }

        if (jsonPtr != IntPtr.Zero)
            Marshal.FreeHGlobal(jsonPtr);

        if (code == 0) return true;

        error = code switch
        {
            2 => "이 파일은 압축파일로 열 수 없습니다.",
            3 => "메모리가 부족합니다.",
            4 => "압축 해제에 실패했습니다.",
            5 => "압축 파일 안에 안전하지 않은 경로가 있어 작업을 중단했습니다.",
            6 => "이름만 대소문자가 다른 항목이 있어 충돌합니다.",
            7 => "대상 위치에 같은 이름의 파일이 이미 있습니다. 덮어쓰지 않았습니다.",
            _ => $"압축 엔진 오류 (코드 {code})"
        };
        return false;
    }
}

/// <summary>네이티브 어댑터가 돌려주는 항목 정보.</summary>
internal sealed class NativeArchiveItem
{
    public string Path { get; set; } = string.Empty;
    public long Size { get; set; }
    public bool IsDirectory { get; set; }
}
