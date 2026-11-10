using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace EoingZip.Services;

/// <summary>
/// 7z.dll 직접 호출 어댑터.
///
/// 왜 CLI 대신 DLL인가:
///   7z.exe는 암호를 -p 인수로만 받을 수 있고 콘솔 프롬프트를 지원하지 않는다
///   (stdin 전달은 실제 시험에서 exit 2 + "Wrong password"로 실패함을 확인했다).
///   따라서 CLI를 쓰면 암호가 프로세스 명령줄에 남는다.
///   DLL의 ICryptoGetTextPassword2 콜백을 쓰면 암호는 메모리 안에서만 전달된다.
///
/// GUID와 vtable 순서는 동봉된 공식 대응 소스에서 확인했다:
///   CPP/7zip/IDecl.h            : GUID 접두부 23170F69-40C1-278A
///   CPP/7zip/Archive/IArchive.h : IInArchive(0x60) / IArchiveExtractCallback(0x20) / IArchiveOpenCallback(0x10)
///   CPP/7zip/IPassword.h         : ICryptoGetTextPassword2(0x11), BSTR 기반
/// </summary>
internal sealed class SevenZipLibrary
{
    private readonly string _libraryPath;

    public SevenZipLibrary(string? libraryPath = null)
    {
        _libraryPath = libraryPath ?? FindLibraryPath();
    }

    public bool IsAvailable => File.Exists(_libraryPath);

    public string LibraryPath => _libraryPath;

    private static string FindLibraryPath()
    {
        var appDir = AppContext.BaseDirectory;

        foreach (var candidate in new[]
                 {
                     Path.Combine(appDir, "7z.dll"),
                     Path.Combine(appDir, "7zip", "7z.dll")
                 })
        {
            if (File.Exists(candidate)) return candidate;
        }

        return "7z.dll";
    }

    /// <summary>항목 처리回调. null을 반환하면 해당 항목은 건너뛴다.</summary>
    internal delegate ISequentialOutStream? ItemHandler(uint index, ArchiveEntry entry);

    /// <summary>
    /// 암호 없이 목록을 읽습니다. (암호가 걸려도 ZIP 헤더는 비암호화라 항목 목록은 읽힌다)
    /// </summary>
    public List<ArchiveEntry> ListEntries(string archivePath, CancellationToken ct)
    {
        var result = new List<ArchiveEntry>();
        Run(archivePath, null, SevenZipNative.AskMode.Ask,
            (index, entry) => { result.Add(entry); return null; }, ct, out _, out _);
        return result;
    }

    /// <summary>
    /// 무결성 검사만 수행합니다.
    /// </summary>
    public bool TestIntegrity(string archivePath, string? password, CancellationToken ct, out string error)
    {
        var failures = 0;
        Run(archivePath, password, SevenZipNative.AskMode.Test,
            (index, entry) =>
            {
                if (!entry.IsDirectory) failures++;
                return null;
            }, ct, out var operationResult, out error);

        return failures == 0 && operationResult == SevenZipNative.S_OK;
    }

    /// <summary>
    /// 지정한 항목만 추출합니다.
    /// </summary>
    public ExtractionOutcome Extract(
        string archivePath,
        string destinationFolder,
        string? password,
        IReadOnlyCollection<uint>? selectedIndices,
        CollisionPolicy collisionPolicy,
        Action<string>? onFileStart,
        Action<long>? onBytesWritten,
        CancellationToken ct,
        out string error)
    {
        var outcome = new ExtractionOutcome();
        long written = 0;

        Run(archivePath, password, SevenZipNative.AskMode.Extract,
            (index, entry) =>
            {
                ct.ThrowIfCancellationRequested();

                if (entry.IsDirectory)
                {
                    var dirPath = ResolveSafePath(destinationFolder, entry.Path);
                    if (dirPath == null)
                        throw new ArchiveSafetyException($"위험한 경로가 포함되어 있어 작업을 중단합니다: {entry.Path}");

                    Directory.CreateDirectory(dirPath);
                    outcome.Directories.Add(dirPath);
                    return null;
                }

                var targetPath = ResolveSafePath(destinationFolder, entry.Path);
                if (targetPath == null)
                    throw new ArchiveSafetyException($"위험한 경로가 포함되어 있어 작업을 중단합니다: {entry.Path}");

                var finalPath = ApplyCollisionPolicy(targetPath, collisionPolicy);
                var parent = Path.GetDirectoryName(finalPath);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                onFileStart?.Invoke(entry.Path);

                return new FileSink(finalPath, bytes =>
                {
                    written = bytes;
                    onBytesWritten?.Invoke(bytes);
                });
            }, selectedIndices, ct, out var operationResult, out error);

        outcome.OperationResult = operationResult;
        return outcome;
    }

    /// <summary>
    /// 추출 항목 경로가 대상 폴더 밖으로 나가지 않는지 검증합니다.
    /// 상위 경로·절대경로·드라이브·UNC·예약 이름·ADS·잘못된 문자를 모두 차단합니다.
    /// </summary>
    internal static string? ResolveSafePath(string destinationFolder, string entryPath)
    {
        if (string.IsNullOrEmpty(entryPath)) return null;

        var normalized = entryPath.Replace('\\', '/');

        // 절대 경로 / 드라이브 경로 / UNC 경로
        if (normalized.Contains(':')) return null;
        if (normalized.StartsWith("/", StringComparison.Ordinal)) return null;
        if (normalized.StartsWith("//", StringComparison.Ordinal)) return null;

        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (var segment in segments)
        {
            if (segment == "..") return null;                       // 상위 경로 이동
            if (segment == ".") continue;
            if (IsReservedName(segment)) return null;               // Windows 예약 이름
            if (segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
            if (segment.Contains(':')) return null;                // ADS
            if (segment.EndsWith(' ') || segment.EndsWith('.')) return null;
        }

        var root = Path.GetFullPath(destinationFolder);
        var combined = Path.GetFullPath(Path.Combine(root, normalized));

        if (!combined.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return null;

        return combined;
    }

    private static bool IsReservedName(string segment)
    {
        var name = segment.Split('.')[0].ToUpperInvariant();
        if (name.Length == 0) return true;
        if (name is "CON" or "PRN" or "AUX" or "NUL") return true;
        if (name.Length == 4 && (name.StartsWith("COM") || name.StartsWith("LPT")) && char.IsDigit(name[3]))
            return true;
        return false;
    }

    private static string ApplyCollisionPolicy(string targetPath, CollisionPolicy policy)
    {
        if (!File.Exists(targetPath) && !Directory.Exists(targetPath))
            return targetPath;

        switch (policy)
        {
            case CollisionPolicy.Overwrite:
                return targetPath;
            case CollisionPolicy.Rename:
            {
                var directory = Path.GetDirectoryName(targetPath) ?? string.Empty;
                var name = Path.GetFileNameWithoutExtension(targetPath);
                var extension = Path.GetExtension(targetPath);
                for (var i = 1; i < 1000; i++)
                {
                    var candidate = Path.Combine(directory, $"{name} ({i}){extension}");
                    if (!File.Exists(candidate) && !Directory.Exists(candidate))
                        return candidate;
                }
                throw new ArchiveSafetyException("이름 충돌을 해결할 수 없습니다.");
            }
            case CollisionPolicy.Skip:
            default:
                throw new ArchiveSafetyException($"기존 파일이 있어 건너뜁니다: {Path.GetFileName(targetPath)}");
        }
    }

    private void Run(
        string archivePath,
        string? password,
        SevenZipNative.AskMode mode,
        ItemHandler handler,
        CancellationToken ct,
        out int operationResult,
        out string error)
        => Run(archivePath, password, mode, handler, null, ct, out operationResult, out error);

    private void Run(
        string archivePath,
        string? password,
        SevenZipNative.AskMode mode,
        ItemHandler handler,
        IReadOnlyCollection<uint>? selectedIndices,
        CancellationToken ct,
        out int operationResult,
        out string error)
    {
        operationResult = SevenZipNative.S_OK;
        error = string.Empty;

        if (!IsAvailable)
        {
            operationResult = SevenZipNative.E_FAIL;
            error = "압축 엔진 라이브러리(7z.dll)를 찾을 수 없습니다.";
            return;
        }

        var archive = OpenArchive(archivePath, password, out var openError);
        if (archive == null)
        {
            operationResult = SevenZipNative.E_FAIL;
            error = openError;
            return;
        }

        try
        {
            archive.GetNumberOfItems(out _);

            var callback = new ExtractCallback(handler, archive);
            var crypto = new PasswordCallback(password);
            var sink = new ArchiveExtractCallback(callback, crypto);

            IntPtr indices = IntPtr.Zero;
            uint count = 0;
            try
            {
                if (selectedIndices != null && selectedIndices.Count > 0)
                {
                    var array = selectedIndices.ToArray();

                    var bytes = new byte[array.Length * sizeof(uint)];
                    Buffer.BlockCopy(array, 0, bytes, 0, bytes.Length);

                    indices = Marshal.AllocHGlobal(bytes.Length);
                    Marshal.Copy(bytes, 0, indices, bytes.Length);
                    count = (uint)array.Length;
                }

                operationResult = archive.Extract(indices, count,
                    mode == SevenZipNative.AskMode.Test ? 1 : 0, sink, crypto);
            }
            finally
            {
                if (indices != IntPtr.Zero) Marshal.FreeHGlobal(indices);
            }

            if (operationResult != SevenZipNative.S_OK)
            {
                error = callback.LastError;
                if (string.IsNullOrEmpty(error))
                    error = SevenZipNative.GetLastErrorText(operationResult);
            }
        }
        catch (ArchiveSafetyException ex)
        {
            operationResult = SevenZipNative.E_ABORT;
            error = ex.Message;
        }
        finally
        {
            try { archive.Close(); } catch { /* 무시 */ }
        }
    }

    private IInArchive? OpenArchive(string archivePath, string? password, out string error)
    {
        error = string.Empty;

        var iid = typeof(IInArchive).GUID;

        object? archiveObject = null;

        // 형식에 맞는 핸들러 CLSID로 시도한다. (공식 소스 RegisterArc.h의 형식 ID 기준)
        var candidates = new[]
        {
            SevenZipClsid.ZipHandler,
            SevenZipClsid.SevenZipHandler
        };

        var hr = -1;
        foreach (var candidate in candidates)
        {
            var clsid = candidate;
            archiveObject = null;
            hr = NativeMethods.CreateObject(ref clsid, ref iid, out archiveObject);
            if (hr == 0 && archiveObject != null) break;
        }

        if (hr != 0 || archiveObject == null)
        {
            error = $"압축 엔진 초기화에 실패했습니다. (HRESULT=0x{hr:X8})";
            return null;
        }

        var archive = (IInArchive)archiveObject;

        try
        {
            var stream = new FileInStream(File.OpenRead(archivePath));
            var openCallback = new OpenCallback(password);

            var hrOpen = archive.Open(stream, IntPtr.Zero, openCallback);
            GC.KeepAlive(openCallback);
            GC.KeepAlive(stream);

            if (hrOpen != 0)
            {
                error = $"이 파일은 압축파일로 열 수 없습니다. (HRESULT=0x{hrOpen:X8}, OpenCallback={typeof(IArchiveOpenCallback).GUID}, Password={typeof(ICryptoGetTextPassword2).GUID})";
                try { archive.Close(); } catch { /* 무시 */ }
                return null;
            }

            return archive;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            try { archive.Close(); } catch { /* 무시 */ }
            return null;
        }
    }

    /// <summary>
    /// 항목 메타데이터를 조회합니다. (IInArchive.GetProperty)
    /// </summary>
    internal static ArchiveEntry ReadEntry(IInArchive archive, uint index)
    {
        var entry = new ArchiveEntry { Index = index };

        if (TryGetStringProperty(archive, index, SevenZipNative.PropertyIds.kpidPath, out var path))
            entry.Path = path;
        if (TryGetStringProperty(archive, index, SevenZipNative.PropertyIds.kpidName, out var name) && string.IsNullOrEmpty(entry.Path))
            entry.Path = name;

        entry.Size = GetInt64Property(archive, index, SevenZipNative.PropertyIds.kpidSize);
        entry.PackedSize = GetInt64Property(archive, index, SevenZipNative.PropertyIds.kpidPackSize);

        var attrib = (int)GetInt64Property(archive, index, SevenZipNative.PropertyIds.kpidAttrib);
        if ((attrib & 0x10) != 0) entry.IsDirectory = true;   // FILE_ATTRIBUTE_DIRECTORY

        if (GetInt64Property(archive, index, SevenZipNative.PropertyIds.kpidIsDir) != 0) entry.IsDirectory = true;
        if (GetInt64Property(archive, index, SevenZipNative.PropertyIds.kpidEncrypted) != 0) entry.IsEncrypted = true;

        entry.ModifiedTime = GetDateTimeProperty(archive, index, SevenZipNative.PropertyIds.kpidMTime);
        return entry;
    }

    private static bool TryGetStringProperty(IInArchive archive, uint index, int propId, out string value)
    {
        value = string.Empty;
        var variant = default(SevenZipNative.PropVariant);
        try
        {
            if (archive.GetProperty(index, propId, out variant) != 0) return false;
            if (variant.vt == 8 && variant.pointerValue != IntPtr.Zero)
            {
                value = Marshal.PtrToStringBSTR(variant.pointerValue) ?? string.Empty;
                return true;
            }
            return false;
        }
        catch
        {
            return false;
        }
        finally
        {
            FreeVariant(variant);
        }
    }

    private static long GetInt64Property(IInArchive archive, uint index, int propId)
    {
        var variant = default(SevenZipNative.PropVariant);
        try
        {
            if (archive.GetProperty(index, propId, out variant) != 0) return 0;
            return variant.vt switch
            {
                3 => variant.intValue,           // VT_I4
                19 => variant.longValue,        // VT_I8
                20 => (long)variant.ulongValue, // VT_UI8
                21 => variant.uintValue,        // VT_UI4
                _ => 0
            };
        }
        catch
        {
            return 0;
        }
        finally
        {
            FreeVariant(variant);
        }
    }

    private static DateTime GetDateTimeProperty(IInArchive archive, uint index, int propId)
    {
        var variant = default(SevenZipNative.PropVariant);
        try
        {
            if (archive.GetProperty(index, propId, out variant) != 0) return DateTime.MinValue;
            if (variant.vt != 64 || variant.pointerValue == IntPtr.Zero) return DateTime.MinValue;

            var fileTime = Marshal.PtrToStructure<System.Runtime.InteropServices.ComTypes.FILETIME>(variant.pointerValue);
            try
            {
                return DateTime.FromFileTimeUtc(fileTime.dwHighDateTime << 32 | fileTime.dwLowDateTime).ToLocalTime();
            }
            catch
            {
                return DateTime.MinValue;
            }
        }
        catch
        {
            return DateTime.MinValue;
        }
        finally
        {
            FreeVariant(variant);
        }
    }

    private static void FreeVariant(SevenZipNative.PropVariant variant)
    {
        try
        {
            if (variant.vt == 8 && variant.pointerValue != IntPtr.Zero)
                Marshal.FreeBSTR(variant.pointerValue);
        }
        catch
        {
            // 해제 실패는 무시
        }
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);
    }
}
