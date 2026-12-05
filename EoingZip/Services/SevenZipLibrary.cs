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
        var dirs = new[]
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(typeof(SevenZipLibrary).Assembly.Location) ?? string.Empty
        };

        foreach (var dir in dirs)
        {
            if (string.IsNullOrEmpty(dir)) continue;
            foreach (var candidate in new[]
                     {
                         Path.Combine(dir, "7z.dll"),
                         Path.Combine(dir, "7zip", "7z.dll")
                     })
            {
                if (File.Exists(candidate)) return candidate;
            }
        }

        return "7z.dll";
    }

    /// <summary>항목 처리回调. null을 반환하면 해당 항목은 건너뛴다.</summary>
    internal delegate ISequentialOutStream? ItemHandler(uint index, ArchiveEntry entry);

    /// <summary>
    /// 목록을 읽습니다. (암호가 걸린 헤더 암호화 아카이브는 password를 전달합니다)
    /// </summary>
    public List<ArchiveEntry> ListEntries(string archivePath, CancellationToken ct, string? password = null)
    {
        var result = new List<ArchiveEntry>();
        var archive = OpenArchive(archivePath, password, out var openError, out var backingStream);
        if (archive == null)
        {
            backingStream?.Dispose();
            if (!string.IsNullOrEmpty(openError))
                throw new InvalidOperationException(openError);
            return result;
        }

        try
        {
            archive.GetNumberOfItems(out var count);
            for (uint i = 0; i < count; i++)
            {
                ct.ThrowIfCancellationRequested();
                result.Add(ReadEntry(archive, i));
            }
        }
        finally
        {
            try { archive.Close(); } catch { /* 무시 */ }
            backingStream?.Dispose();
        }
        return result;
    }

    /// <summary>
    /// 무결성 검사만 수행합니다.
    /// </summary>
    public bool TestIntegrity(string archivePath, string? password, CancellationToken ct, out string error)
    {
        Run(archivePath, password, SevenZipNative.AskMode.Test,
            (index, entry) => null, ct, out var operationResult, out error);

        return operationResult == SevenZipNative.S_OK;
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

        var archive = OpenArchive(archivePath, password, out var openError, out var backingStream);
        if (archive == null)
        {
            backingStream?.Dispose();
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
            uint count = uint.MaxValue;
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
            backingStream?.Dispose();
        }
    }

    private IInArchive? OpenArchive(string archivePath, string? password, out string error, out FileStream? backingStream)
    {
        error = string.Empty;
        backingStream = null;
        var iid = typeof(IInArchive).GUID;

        var ext = Path.GetExtension(archivePath).ToLowerInvariant();
        var primary = ext switch
        {
            ".7z" => SevenZipClsid.SevenZipHandler,
            ".rar" => SevenZipClsid.Rar5Handler,
            ".tar" => SevenZipClsid.TarHandler,
            ".gz" or ".tgz" => SevenZipClsid.GZipHandler,
            ".bz2" or ".tbz2" => SevenZipClsid.BZip2Handler,
            ".xz" or ".txz" => SevenZipClsid.XzHandler,
            ".zst" => SevenZipClsid.ZstdHandler,
            ".cab" => SevenZipClsid.CabHandler,
            ".iso" => SevenZipClsid.IsoHandler,
            _ => SevenZipClsid.ZipHandler
        };

        var all = new[]
        {
            primary,
            SevenZipClsid.ZipHandler,
            SevenZipClsid.SevenZipHandler,
            SevenZipClsid.Rar5Handler,
            SevenZipClsid.RarHandler,
            SevenZipClsid.TarHandler,
            SevenZipClsid.GZipHandler,
            SevenZipClsid.BZip2Handler,
            SevenZipClsid.XzHandler,
            SevenZipClsid.ZstdHandler,
            SevenZipClsid.CabHandler,
            SevenZipClsid.IsoHandler
        }.Distinct();

        foreach (var candidate in all)
        {
            var clsid = candidate;
            var hr = NativeMethods.CreateObject(ref clsid, ref iid, out var archiveObject);
            if (hr != 0 || archiveObject == null)
            {
                error = $"압축 엔진 초기화에 실패했습니다. (HRESULT=0x{hr:X8})";
                continue;
            }

            var archive = (IInArchive)archiveObject;
            FileStream? fs = null;
            try
            {
                fs = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var stream = new FileInStream(fs);
                var openCallback = new OpenCallback(password);

                var hrOpen = archive.Open(stream, IntPtr.Zero, openCallback);
                GC.KeepAlive(openCallback);
                GC.KeepAlive(stream);

                if (hrOpen == 0)
                {
                    backingStream = fs;
                    return archive;
                }

                error = $"이 파일은 압축파일로 열 수 없습니다. (HRESULT=0x{hrOpen:X8})";
                try { archive.Close(); } catch { /* 무시 */ }
                fs.Dispose();
            }
            catch (Exception ex)
            {
                error = ex.Message;
                try { archive.Close(); } catch { /* 무시 */ }
                fs?.Dispose();
            }
        }

        return null;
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
            if (variant.vt != 64 || variant.longValue <= 0) return DateTime.MinValue;

            return DateTime.FromFileTimeUtc(variant.longValue).ToLocalTime();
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

    /// <summary>
    /// 7z.dll COM(IOutArchive)을 통해 압축파일을 생성합니다.
    /// 암호는 ICryptoGetTextPassword2 BSTR 콜백으로만 전달되어 명령줄에 노출되지 않습니다.
    /// </summary>
    public void CreateArchive(
        IReadOnlyList<string> sourcePaths,
        string outputArchivePath,
        string? password,
        CompressionLevel level,
        Action<string>? onFileStart,
        Action<long>? onBytesProcessed,
        CancellationToken ct)
    {
        var isSevenZip = string.Equals(
            Path.GetExtension(outputArchivePath), ".7z", StringComparison.OrdinalIgnoreCase);

        var clsid = isSevenZip ? SevenZipClsid.SevenZipHandler : SevenZipClsid.ZipHandler;
        var iid = typeof(IOutArchive).GUID;

        var hr = NativeMethods.CreateObject(ref clsid, ref iid, out var obj);
        if (hr != 0 || obj is not IOutArchive outArchive)
            throw new InvalidOperationException($"압축 생성 엔진 초기화에 실패했습니다. (HRESULT=0x{hr:X8})");

        var entries = CollectCompressEntries(sourcePaths);
        if (entries.Count == 0)
            throw new InvalidOperationException("압축할 파일이나 폴더를 찾을 수 없습니다.");

        if (outArchive is ISetProperties setProps)
        {
            var levelVal = level switch
            {
                CompressionLevel.Fast => 1u,
                CompressionLevel.Maximum => 9u,
                _ => 5u
            };
            var names = new[] { "x", "mt" };
            var v0 = new SevenZipNative.PropVariant { vt = 19, uintValue = levelVal }; // VT_UI4
            var v1 = new SevenZipNative.PropVariant { vt = 11, intValue = -1 };       // VT_BOOL TRUE
            var propSize = Marshal.SizeOf<SevenZipNative.PropVariant>();
            var valuesPtr = Marshal.AllocHGlobal(propSize * 2);
            try
            {
                Marshal.Copy(new byte[propSize * 2], 0, valuesPtr, propSize * 2);
                Marshal.StructureToPtr(v0, valuesPtr, false);
                Marshal.StructureToPtr(v1, valuesPtr + propSize, false);
                setProps.SetProperties(names, valuesPtr, 2);
            }
            finally
            {
                Marshal.FreeHGlobal(valuesPtr);
            }
        }

        var parentDir = Path.GetDirectoryName(outputArchivePath);
        if (!string.IsNullOrEmpty(parentDir))
            Directory.CreateDirectory(parentDir);

        var tempPath = outputArchivePath + ".eoingtmp";
        try
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);

            using (var outStream = new FileOutStream(tempPath))
            using (var callback = new ArchiveUpdateCallback(entries, password, onFileStart, onBytesProcessed, ct))
            {
                var result = outArchive.UpdateItems(outStream, (uint)entries.Count, callback);
                GC.KeepAlive(callback);

                if (result != SevenZipNative.S_OK)
                {
                    ct.ThrowIfCancellationRequested();
                    throw new InvalidOperationException(SevenZipNative.GetLastErrorText(result));
                }
            }

            File.Move(tempPath, outputArchivePath, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { /* 무시 */ }
            throw;
        }
    }

    private static List<CompressEntry> CollectCompressEntries(IReadOnlyList<string> sourcePaths)
    {
        var entries = new List<CompressEntry>();
        foreach (var rawPath in sourcePaths)
        {
            if (string.IsNullOrWhiteSpace(rawPath)) continue;

            if (File.Exists(rawPath))
            {
                var fi = new FileInfo(rawPath);
                entries.Add(new CompressEntry
                {
                    FullPath = fi.FullName,
                    ArchivePath = fi.Name,
                    IsDirectory = false,
                    Size = fi.Length,
                    Attributes = (uint)fi.Attributes,
                    LastWriteTimeUtc = fi.LastWriteTimeUtc
                });
            }
            else if (Directory.Exists(rawPath))
            {
                var rootInfo = new DirectoryInfo(rawPath.TrimEnd('\\', '/'));
                var rootName = rootInfo.Name;
                var baseLen = rootInfo.FullName.Length;

                entries.Add(new CompressEntry
                {
                    FullPath = rootInfo.FullName,
                    ArchivePath = rootName,
                    IsDirectory = true,
                    Size = 0,
                    Attributes = (uint)rootInfo.Attributes,
                    LastWriteTimeUtc = rootInfo.LastWriteTimeUtc
                });

                foreach (var dir in Directory.EnumerateDirectories(rootInfo.FullName, "*", SearchOption.AllDirectories))
                {
                    var di = new DirectoryInfo(dir);
                    var rel = Path.Combine(rootName, di.FullName[baseLen..].TrimStart('\\', '/'));
                    entries.Add(new CompressEntry
                    {
                        FullPath = di.FullName,
                        ArchivePath = rel,
                        IsDirectory = true,
                        Size = 0,
                        Attributes = (uint)di.Attributes,
                        LastWriteTimeUtc = di.LastWriteTimeUtc
                    });
                }

                foreach (var file in Directory.EnumerateFiles(rootInfo.FullName, "*", SearchOption.AllDirectories))
                {
                    var fi = new FileInfo(file);
                    var rel = Path.Combine(rootName, fi.FullName[baseLen..].TrimStart('\\', '/'));
                    entries.Add(new CompressEntry
                    {
                        FullPath = fi.FullName,
                        ArchivePath = rel,
                        IsDirectory = false,
                        Size = fi.Length,
                        Attributes = (uint)fi.Attributes,
                        LastWriteTimeUtc = fi.LastWriteTimeUtc
                    });
                }
            }
        }
        return entries;
    }
}
