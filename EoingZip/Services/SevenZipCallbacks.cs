using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace EoingZip.Services;

/// <summary>
/// 7z.dll이 호출하는 COM 콜백 구현체들.
/// 암호는 BSTR로만 전달되고 메모리에서 즉시 해제된다.
/// 프로세스 명령줄·환경변수·임시 파일에는 남지 않는다.
/// </summary>
internal static class NativeMethods
{
    [DllImport("7z.dll", EntryPoint = "CreateObject")]
    internal static extern int CreateObject(
        ref Guid clsid,
        ref Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out object outObject);
}

/// <summary>
/// 아카이브 핸들러 CLSID.
/// 공식 소스 기준: CLSID_CArchiveHandler = {23170F69-40C1-278A-1000-000110000000} 이고
/// Data4[5] 자리가 형식 ID(CLS_ARC_ID_ITEM)다. ZIP은 id=1, 7z는 id=0.
/// (RegisterArc.h의 REGISTER_ARC_IO("zip", ..., 1, ...) / ArchiveExports.cpp의 FindFormatCalssId)
/// </summary>
internal static class SevenZipClsid
{
    internal static readonly Guid ZipHandler = new("23170F69-40C1-278A-1000-000110010000");
    internal static readonly Guid BZip2Handler = new("23170F69-40C1-278A-1000-000110020000");
    internal static readonly Guid RarHandler = new("23170F69-40C1-278A-1000-000110030000");
    internal static readonly Guid SevenZipHandler = new("23170F69-40C1-278A-1000-000110070000");
    internal static readonly Guid CabHandler = new("23170F69-40C1-278A-1000-000110080000");
    internal static readonly Guid XzHandler = new("23170F69-40C1-278A-1000-0001100C0000");
    internal static readonly Guid ZstdHandler = new("23170F69-40C1-278A-1000-0001100E0000");
    internal static readonly Guid Rar5Handler = new("23170F69-40C1-278A-1000-000110CC0000");
    internal static readonly Guid IsoHandler = new("23170F69-40C1-278A-1000-000110E70000");
    internal static readonly Guid TarHandler = new("23170F69-40C1-278A-1000-000110EE0000");
    internal static readonly Guid GZipHandler = new("23170F69-40C1-278A-1000-000110EF0000");
}

/// <summary>COM IUnknown GUID.</summary>
[ComImport]
[Guid("00000000-0000-0000-C000-000000000046")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IUnknown
{
}

/// <summary>
/// 7-Zip 인터페이스 GUID.
/// 공식 소스 CPP/7zip/IDecl.h의 Z7_DECL_IFACE_7ZIP_SUB는
/// Data4 = {0,0,0,groupId,0,subId,0,0} 형식이다.
///   archive 계열: groupId = 0x06 (Z7_IFACE_CONSTR_ARCHIVE_SUB)
///   stream 계열: groupId = 0x03 (Z7_IFACE_CONSTR_STREAM_SUB)
///   password 계열: groupId = 0x05 (Z7_IFACE_CONSTR_PASSWORD, subId 0x10/0x11)
/// </summary>
internal static class SevenZipIids
{
    internal static readonly Guid IInArchive = new("23170F69-40C1-278A-0000-000600600000");
    internal static readonly Guid IArchiveOpenCallback = new("23170F69-40C1-278A-0000-000600100000");
    internal static readonly Guid IArchiveExtractCallback = new("23170F69-40C1-278A-0000-000600200000");
    internal static readonly Guid ICryptoGetTextPassword2 = new("23170F69-40C1-278A-0000-000500110000");
    internal static readonly Guid ICryptoGetTextPassword = new("23170F69-40C1-278A-0000-000500100000");
    internal static readonly Guid ISequentialInStream = new("23170F69-40C1-278A-0000-000300010000");
    internal static readonly Guid ISequentialOutStream = new("23170F69-40C1-278A-0000-000300020000");
}

/// <summary>
/// 7z.dll에 아카이브를 요청할 때 사용하는 COM 인터페이스.
/// IInArchive vtable (공식 소스 IArchive.h 기준):
///   Open, Close, GetNumberOfItems, GetProperty, Extract, GetArchiveProperty,
///   GetNumberOfProperties, GetPropertyInfo, GetNumberOfArchiveProperties, GetArchivePropertyInfo
/// </summary>
[ComImport]
[Guid("23170F69-40C1-278A-0000-000600600000")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IInArchive
{
    [PreserveSig]
    int Open(IInStreamImpl stream, IntPtr maxCheckStartPosition, IArchiveOpenCallback openCallback);

    [PreserveSig]
    int Close();

    [PreserveSig]
    int GetNumberOfItems(out uint numItems);

    [PreserveSig]
    int GetProperty(uint index, int propID, out SevenZipNative.PropVariant value);

    [PreserveSig]
    int Extract(IntPtr indices, uint numItems, int testMode, IArchiveExtractCallbackImpl extractCallback, ICryptoGetTextPassword2 cryptoGetTextPassword);

    [PreserveSig]
    int GetArchiveProperty(int propID, out SevenZipNative.PropVariant value);

    [PreserveSig]
    int GetNumberOfProperties(out uint numProps);

    [PreserveSig]
    int GetPropertyInfo(uint index, out IntPtr name, out int propID, out IntPtr varType);

    [PreserveSig]
    int GetNumberOfArchiveProperties(out uint numProps);

    [PreserveSig]
    int GetArchivePropertyInfo(uint index, out IntPtr name, out int propID, out IntPtr varType);
}

/// <summary>
/// 아카이브를 열 때 암호를 요청하는 콜백.
/// IArchiveOpenCallback vtable: SetTotal(const UInt64*, const UInt64*), SetCompleted(...)
/// </summary>
[ComImport]
[Guid("23170F69-40C1-278A-0000-000600100000")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IArchiveOpenCallback
{
    [PreserveSig]
    int SetTotal(IntPtr files, IntPtr bytes);

    [PreserveSig]
    int SetCompleted(IntPtr files, IntPtr bytes);
}

/// <summary>
/// 7z.dll이 실제로 요구하는 암호 콜백.
/// 7z.dll은 extractCallback에서 IID_ICryptoGetTextPassword(subId 0x10)를 QueryInterface로 요구한다.
/// (공식 소스 CPP/7zip/Archive/Zip/ZipHandler.cpp의
///  extractCallback->QueryInterface(IID_ICryptoGetTextPassword, (void **)&amp;getTextPassword))
/// ICryptoGetTextPassword2(subId 0x11)도 함께 노출해 두 버전 모두 지원한다.
/// </summary>
[ComImport]
[Guid("23170F69-40C1-278A-0000-000500100000")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ICryptoGetTextPassword
{
    /// <summary>암호를 BSTR로 반환한다. 호출자가 SysFreeString로 해제 responsibility을 가진다.</summary>
    [PreserveSig]
    int CryptoGetTextPassword(out IntPtr bstrPassword);
}

/// <summary>
/// 7z.dll이 암호를 요청할 때 호출하는 콜백.
/// ICryptoGetTextPassword2 vtable: CryptoGetTextPassword2(Int32 *passwordIsDefined, BSTR *password)
/// </summary>
[ComImport]
[Guid("23170F69-40C1-278A-0000-000500110000")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ICryptoGetTextPassword2
{
    [PreserveSig]
    int CryptoGetTextPassword2(out int passwordIsDefined, out IntPtr bstrPassword);
}

/// <summary>충돌 처리 정책.</summary>
internal enum CollisionPolicy
{
    Skip,
    Overwrite,
    Rename
}

/// <summary>압축 내부 항목 정보 (7z.dll 직접 조회).</summary>
internal sealed class ArchiveEntry
{
    public uint Index { get; set; }
    public string Path { get; set; } = string.Empty;
    public long Size { get; set; }
    public long PackedSize { get; set; }
    public bool IsDirectory { get; set; }
    public bool IsEncrypted { get; set; }
    public DateTime ModifiedTime { get; set; }
}

/// <summary>위험한 항목 때문에 작업이 중단되었음을 나타내는 예외.</summary>
internal sealed class ArchiveSafetyException : Exception
{
    public ArchiveSafetyException(string message) : base(message) { }
}

/// <summary>추출 결과.</summary>
internal sealed class ExtractionOutcome
{
    public List<string> Directories { get; } = new();
    public int OperationResult { get; set; }
}

/// <summary>
/// 파일을 읽기 위한 7z.dll 입력 스트림.
/// ISequentialInStream vtable: Read
/// </summary>
internal sealed class FileInStream : IInStreamImpl, ISequentialInStreamImpl
{
    private readonly FileStream _stream;

    public FileInStream(FileStream stream)
    {
        _stream = stream;
    }

    public int Read(byte[] data, uint size, IntPtr processedSize)
    {
        var read = _stream.Read(data, 0, (int)size);
        if (processedSize != IntPtr.Zero)
            Marshal.WriteInt32(processedSize, read);
        return 0;
    }

    public int Seek(long offset, uint seekOrigin, IntPtr newPosition)
    {
        var origin = seekOrigin switch
        {
            0 => SeekOrigin.Begin,
            1 => SeekOrigin.Current,
            2 => SeekOrigin.End,
            _ => SeekOrigin.Begin
        };
        var pos = _stream.Seek(offset, origin);
        if (newPosition != IntPtr.Zero)
            Marshal.WriteInt64(newPosition, pos);
        return 0;
    }
}

[ComImport]
[Guid("23170F69-40C1-278A-0000-000300030000")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IInStreamImpl
{
    [PreserveSig]
    int Read([Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] byte[] data, uint size, IntPtr processedSize);

    [PreserveSig]
    int Seek(long offset, uint seekOrigin, IntPtr newPosition);
}

/// <summary>
/// 7z.dll에 파일 스트림을 넘길 때 사용하는 읽기 전용 스트림.
/// GUID는 7-Zip 고유 값이다 (공식 소스 CPP/7zip/IStream.h: Z7_IFACE_CONSTR_STREAM(ISequentialInStream, 0x01)).
/// Microsoft 표준 ISequentialInStream GUID와 다르므로 혼동하지 않는다.
/// </summary>
[ComImport]
[Guid("23170F69-40C1-278A-0000-000300010000")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISequentialInStreamImpl
{
    [PreserveSig]
    int Read([Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] byte[] data, uint size, IntPtr processedSize);
}

/// <summary>
/// 7z.dll이 추출 스트림을 받을 때 사용하는 인터페이스.
/// GUID는 7-Zip 고유 값이다 (공식 소스 CPP/7zip/IStream.h: Z7_IFACE_CONSTR_STREAM(ISequentialOutStream, 0x02)).
/// </summary>
[ComImport]
[Guid("23170F69-40C1-278A-0000-000300020000")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISequentialOutStream
{
    [PreserveSig]
    int Write([In, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] byte[] data, uint size, IntPtr processedSize);
}

/// <summary>
/// 7z.dll이 암호를 요청할 때 호출하는 콜백.
/// ICryptoGetTextPassword2: CryptoGetTextPassword2(Int32 *passwordIsDefined, BSTR *password)
/// </summary>
internal sealed class PasswordCallback : ICryptoGetTextPassword2, ICryptoGetTextPassword
{
    private readonly string? _password;

    public PasswordCallback(string? password)
    {
        _password = password;
    }

    public bool Provided => _password != null;

    /// <summary>
    /// 암호를 BSTR로 반환합니다. 호출자가 SysFreeString로 해제할 responsibility을 가집니다.
    /// </summary>
    public int CryptoGetTextPassword2(out int passwordIsDefined, out IntPtr bstrPassword)
    {
        if (_password == null)
        {
            passwordIsDefined = 0;
            bstrPassword = IntPtr.Zero;
            return 0;
        }

        // 요청된 순간에만 평문 BSTR를 만들고, 호출자가 해제하도록 넘긴다.
        bstrPassword = Marshal.StringToBSTR(_password);
        passwordIsDefined = 1;
        return 0;
    }

    public int CryptoGetTextPassword(out IntPtr bstrPassword)
    {
        if (_password == null)
        {
            bstrPassword = IntPtr.Zero;
            return 0;
        }

        bstrPassword = Marshal.StringToBSTR(_password);
        return 0;
    }

    // --- IUnknown ---
    public int QueryInterface(Guid iid, out IntPtr ppv)
    {
        if (iid == typeof(ICryptoGetTextPassword).GUID ||
            iid == typeof(ICryptoGetTextPassword2).GUID ||
            iid == typeof(IUnknown).GUID)
        {
            ppv = Marshal.GetIUnknownForObject(this);
            return 0;
        }

        ppv = IntPtr.Zero;
        return unchecked((int)0x80004002);
    }

    public uint AddRef() => 1;

    public uint Release() => 1;
}

/// <summary>
/// 아카이브를 열 때의 콜백.
/// IArchiveOpenCallback vtable (공식 소스 IArchive.h):
///   IUnknown (QueryInterface, AddRef, Release), SetTotal, SetCompleted
/// 네이티브 COM 콜백이므로 IUnknown 3개를 직접 구현한다.
/// </summary>
internal sealed class OpenCallback : IArchiveOpenCallback, ICryptoGetTextPassword2, ICryptoGetTextPassword
{
    private readonly PasswordCallback _password;
    private int _refCount = 1;

    public OpenCallback(string? password)
    {
        _password = new PasswordCallback(password);
    }

    public bool PasswordRejected { get; private set; }

    // --- IUnknown ---
    public int QueryInterface(Guid iid, out IntPtr ppv)
    {
        if (iid == typeof(IArchiveOpenCallback).GUID ||
            iid == typeof(ICryptoGetTextPassword).GUID ||
            iid == typeof(ICryptoGetTextPassword2).GUID ||
            iid == typeof(IUnknown).GUID)
        {
            ppv = Marshal.GetIUnknownForObject(this);
            AddRef();
            return 0;
        }

        ppv = IntPtr.Zero;
        return unchecked((int)0x80004002);
    }

    public uint AddRef()
    {
        return (uint)Interlocked.Increment(ref _refCount);
    }

    public uint Release()
    {
        var value = Interlocked.Decrement(ref _refCount);
        if (value == 0)
            GC.SuppressFinalize(this);
        return (uint)Math.Max(value, 0);
    }

    // --- IArchiveOpenCallback ---
    public int SetTotal(IntPtr files, IntPtr bytes) => 0;

    public int SetCompleted(IntPtr files, IntPtr bytes) => 0;

    // 7z.dll은 아카이브를 열 때 이 객체에서 ICryptoGetTextPassword2를 QueryInterface로 요구한다.
    public int CryptoGetTextPassword2(out int passwordIsDefined, out IntPtr bstrPassword)
        => _password.CryptoGetTextPassword2(out passwordIsDefined, out bstrPassword);

    public int CryptoGetTextPassword(out IntPtr bstrPassword)
        => _password.CryptoGetTextPassword(out bstrPassword);
}

/// <summary>추출 항목별 처리를 수행하는 콜백 구현체.</summary>
internal sealed class ExtractCallback
{
    private readonly SevenZipLibrary.ItemHandler _handler;
    private readonly IInArchive _archive;
    private readonly Dictionary<uint, ArchiveEntry> _entryCache = new();

    public ExtractCallback(SevenZipLibrary.ItemHandler handler, IInArchive archive)
    {
        _handler = handler;
        _archive = archive;
    }

    public string LastError { get; set; } = string.Empty;

    /// <summary>항목 인덱스에 해당하는 메타데이터를 읽습니다.</summary>
    public ArchiveEntry? ResolveEntry(uint index)
    {
        if (_entryCache.TryGetValue(index, out var cached))
            return cached;

        var entry = SevenZipLibrary.ReadEntry(_archive, index);
        _entryCache[index] = entry;
        return entry;
    }

    /// <summary>항목 처리자가 반환한 스트림을 만들어 줍니다.</summary>
    public ISequentialOutStream? CreateStream(uint index, ArchiveEntry entry)
    {
        return _handler(index, entry);
    }
}

/// <summary>
/// 추출 콜백의 COM 구현.
/// IArchiveExtractCallback vtable (IProgress 기반):
///   SetTotal(UInt64), SetCompleted(const UInt64*), GetStream, PrepareOperation, SetOperationResult
/// 7z.dll은 항목 암호가 필요하면 이 콜백의 QueryInterface로 ICryptoGetTextPassword2를 요청한다.
/// </summary>
[ComImport]
[Guid("23170F69-40C1-278A-0000-000600200000")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IArchiveExtractCallbackImpl
{
    [PreserveSig]
    int SetTotal(ulong total);

    [PreserveSig]
    int SetCompleted(IntPtr completeValue);

    [PreserveSig]
    int GetStream(uint index, out ISequentialOutStream outStream, SevenZipNative.AskMode askExtractMode);

    [PreserveSig]
    int PrepareOperation(SevenZipNative.AskMode askExtractMode);

    [PreserveSig]
    int SetOperationResult(int opRes);
}

/// <summary>7z.dll에 실제 추출 스트림을 넘기는 COM 래퍼.</summary>
internal sealed class ArchiveExtractCallback : IArchiveExtractCallbackImpl, ICryptoGetTextPassword2, ICryptoGetTextPassword
{
    private readonly ExtractCallback _callback;
    private readonly PasswordCallback _password;
    private FileSink? _sink;
    private int _refCount = 1;

    public ArchiveExtractCallback(ExtractCallback callback, PasswordCallback password)
    {
        _callback = callback;
        _password = password;
    }

    // --- IUnknown ---
    public int QueryInterface(Guid iid, out IntPtr ppv)
    {
        if (iid == typeof(IArchiveExtractCallbackImpl).GUID ||
            iid == typeof(ICryptoGetTextPassword).GUID ||
            iid == typeof(ICryptoGetTextPassword2).GUID ||
            iid == typeof(IUnknown).GUID)
        {
            ppv = Marshal.GetIUnknownForObject(this);
            AddRef();
            return 0;
        }

        ppv = IntPtr.Zero;
        return unchecked((int)0x80004002);
    }

    public uint AddRef() => (uint)Interlocked.Increment(ref _refCount);

    public uint Release()
    {
        var value = Interlocked.Decrement(ref _refCount);
        if (value == 0)
            GC.SuppressFinalize(this);
        return (uint)Math.Max(value, 0);
    }

    // 7z.dll은 항목 암호가 필요하면 이 콜백에서 ICryptoGetTextPassword를 QueryInterface로 요구한다.
    public int CryptoGetTextPassword2(out int passwordIsDefined, out IntPtr bstrPassword)
        => _password.CryptoGetTextPassword2(out passwordIsDefined, out bstrPassword);

    public int CryptoGetTextPassword(out IntPtr bstrPassword)
        => _password.CryptoGetTextPassword(out bstrPassword);

    public int SetTotal(ulong total) => 0;

    public int SetCompleted(IntPtr completeValue) => 0;

    public int GetStream(uint index, out ISequentialOutStream outStream, SevenZipNative.AskMode askExtractMode)
    {
        outStream = null!;

        if (_callback == null) return unchecked((int)0x80004005);

        try
        {
            var entry = _callback.ResolveEntry(index);
            if (entry == null) return unchecked((int)0x80004005);

            var stream = _callback.CreateStream(index, entry);
            if (stream == null)
            {
                outStream = null!;
                return 0; // 건너뛰기
            }

            _sink = stream as FileSink;
            outStream = stream;
            return 0;
        }
        catch (ArchiveSafetyException ex)
        {
            _callback.LastError = ex.Message;
            return unchecked((int)0x80004004);
        }
    }

    public int PrepareOperation(SevenZipNative.AskMode askExtractMode) => 0;

    public int SetOperationResult(int opRes)
    {
        _sink?.Complete();
        _sink = null;
        return 0;
    }
}

/// <summary>추출 결과를 실제 파일로 쓰는 스트림.</summary>
internal sealed class FileSink : ISequentialOutStream
{
    private readonly string _path;
    private readonly Action<long>? _onWritten;
    private FileStream? _stream;
    private long _written;

    public FileSink(string path, Action<long>? onWritten = null)
    {
        _path = path;
        _onWritten = onWritten;
    }

    public int Write(byte[] data, uint size, IntPtr writtenSize)
    {
        try
        {
            _stream ??= new FileStream(_path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 128 * 1024, useAsync: false);
            _stream.Write(data, 0, (int)size);
            _written += size;
            if (writtenSize != IntPtr.Zero)
                Marshal.WriteInt32(writtenSize, (int)size);
            _onWritten?.Invoke(_written);
            return 0;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            if (writtenSize != IntPtr.Zero)
                Marshal.WriteInt32(writtenSize, 0);
            return unchecked((int)0x80004005);
        }
    }

    public string LastError { get; private set; } = string.Empty;

    public int Seek(long offset, int seekOrigin, out long newPosition)
    {
        newPosition = 0;
        return unchecked((int)0x80004001);
    }

    public int SetSize(long newSize) => unchecked((int)0x80004001);

    public void Complete()
    {
        _stream?.Dispose();
        _stream = null;
    }
}

[ComImport]
[Guid("23170F69-40C1-278A-0000-000300040000")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IOutStreamImpl
{
    [PreserveSig]
    int Write([MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] byte[] data, uint size, IntPtr processedSize);

    [PreserveSig]
    int Seek(long offset, uint seekOrigin, IntPtr newPosition);

    [PreserveSig]
    int SetSize(ulong newSize);
}

[ComImport]
[Guid("23170F69-40C1-278A-0000-000600800000")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IArchiveUpdateCallback
{
    [PreserveSig]
    int SetTotal(ulong total);

    [PreserveSig]
    int SetCompleted(IntPtr completeValue);

    [PreserveSig]
    int GetUpdateItemInfo(uint index, out int newData, out int newProps, out uint indexInArchive);

    [PreserveSig]
    int GetProperty(uint index, int propID, IntPtr value);

    [PreserveSig]
    int GetStream(uint index, out ISequentialInStreamImpl? inStream);

    [PreserveSig]
    int SetOperationResult(int operationResult);
}

[ComImport]
[Guid("23170F69-40C1-278A-0000-000600A00000")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IOutArchive
{
    [PreserveSig]
    int UpdateItems(IOutStreamImpl outStream, uint numItems, IArchiveUpdateCallback updateCallback);

    [PreserveSig]
    int GetFileTimeType(out uint type);
}

[ComImport]
[Guid("23170F69-40C1-278A-0000-000600030000")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISetProperties
{
    [PreserveSig]
    int SetProperties(
        [MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr, SizeParamIndex = 2)] string[] names,
        IntPtr values,
        uint numProps);
}

internal sealed class CompressEntry
{
    public string FullPath { get; init; } = string.Empty;
    public string ArchivePath { get; init; } = string.Empty;
    public bool IsDirectory { get; init; }
    public long Size { get; init; }
    public uint Attributes { get; init; }
    public DateTime LastWriteTimeUtc { get; init; }
}

internal sealed class FileOutStream : IOutStreamImpl, ISequentialOutStream, IDisposable
{
    private readonly FileStream _stream;

    public FileOutStream(string path)
    {
        _stream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 128 * 1024, useAsync: false);
    }

    public int Write(byte[] data, uint size, IntPtr processedSize)
    {
        _stream.Write(data, 0, (int)size);
        if (processedSize != IntPtr.Zero)
            Marshal.WriteInt32(processedSize, (int)size);
        return 0;
    }

    public int Seek(long offset, uint seekOrigin, IntPtr newPosition)
    {
        var origin = seekOrigin switch
        {
            0 => SeekOrigin.Begin,
            1 => SeekOrigin.Current,
            2 => SeekOrigin.End,
            _ => SeekOrigin.Begin
        };
        var pos = _stream.Seek(offset, origin);
        if (newPosition != IntPtr.Zero)
            Marshal.WriteInt64(newPosition, pos);
        return 0;
    }

    public int SetSize(ulong newSize)
    {
        _stream.SetLength((long)newSize);
        return 0;
    }

    public void Dispose() => _stream.Dispose();
}

internal sealed class ArchiveUpdateCallback : IArchiveUpdateCallback, ICryptoGetTextPassword2, IDisposable
{
    private readonly IReadOnlyList<CompressEntry> _entries;
    private readonly string? _password;
    private readonly Action<string>? _onFileStart;
    private readonly Action<long>? _onBytesProcessed;
    private readonly CancellationToken _ct;
    private readonly List<FileStream> _openedStreams = new();

    public ArchiveUpdateCallback(
        IReadOnlyList<CompressEntry> entries,
        string? password,
        Action<string>? onFileStart,
        Action<long>? onBytesProcessed,
        CancellationToken ct)
    {
        _entries = entries;
        _password = string.IsNullOrEmpty(password) ? null : password;
        _onFileStart = onFileStart;
        _onBytesProcessed = onBytesProcessed;
        _ct = ct;
    }

    public int SetTotal(ulong total) => 0;

    public int SetCompleted(IntPtr completeValue)
    {
        if (_ct.IsCancellationRequested)
            return SevenZipNative.E_ABORT;

        if (completeValue != IntPtr.Zero)
        {
            var bytes = Marshal.ReadInt64(completeValue);
            _onBytesProcessed?.Invoke(bytes);
        }
        return 0;
    }

    public int GetUpdateItemInfo(uint index, out int newData, out int newProps, out uint indexInArchive)
    {
        newData = 1;
        newProps = 1;
        indexInArchive = uint.MaxValue;
        return 0;
    }

    public int GetProperty(uint index, int propID, IntPtr valuePtr)
    {
        if (valuePtr == IntPtr.Zero) return SevenZipNative.E_INVALIDARG;
        var value = default(SevenZipNative.PropVariant);
        if (index >= _entries.Count)
        {
            Marshal.StructureToPtr(value, valuePtr, false);
            return SevenZipNative.E_INVALIDARG;
        }

        var entry = _entries[(int)index];
        switch (propID)
        {
            case SevenZipNative.PropertyIds.kpidPath:
                value.vt = 8; // VT_BSTR
                value.pointerValue = Marshal.StringToBSTR(entry.ArchivePath);
                break;
            case SevenZipNative.PropertyIds.kpidIsDir:
                value.vt = 11; // VT_BOOL
                value.intValue = entry.IsDirectory ? -1 : 0;
                break;
            case SevenZipNative.PropertyIds.kpidSize:
                value.vt = 21; // VT_UI8
                value.ulongValue = (ulong)entry.Size;
                break;
            case SevenZipNative.PropertyIds.kpidAttrib:
                value.vt = 19; // VT_UI4
                value.uintValue = entry.Attributes;
                break;
            case SevenZipNative.PropertyIds.kpidMTime:
                value.vt = 64; // VT_FILETIME
                value.longValue = entry.LastWriteTimeUtc.ToFileTimeUtc();
                break;
        }
        Marshal.StructureToPtr(value, valuePtr, false);
        return 0;
    }

    public int GetStream(uint index, out ISequentialInStreamImpl? inStream)
    {
        inStream = null;
        if (_ct.IsCancellationRequested) return SevenZipNative.E_ABORT;
        if (index >= _entries.Count) return SevenZipNative.E_INVALIDARG;

        var entry = _entries[(int)index];
        _onFileStart?.Invoke(entry.ArchivePath);

        if (entry.IsDirectory)
            return 0;

        var fs = new FileStream(entry.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 128 * 1024);
        lock (_openedStreams) _openedStreams.Add(fs);
        inStream = new FileInStream(fs);
        return 0;
    }

    public int SetOperationResult(int operationResult) => 0;

    public void Dispose()
    {
        lock (_openedStreams)
        {
            foreach (var fs in _openedStreams)
            {
                try { fs.Dispose(); } catch { /* 무시 */ }
            }
            _openedStreams.Clear();
        }
    }

    public int CryptoGetTextPassword2(out int passwordIsDefined, out IntPtr bstrPassword)
    {
        if (_password == null)
        {
            passwordIsDefined = 0;
            bstrPassword = IntPtr.Zero;
            return 0;
        }

        bstrPassword = Marshal.StringToBSTR(_password);
        passwordIsDefined = 1;
        return 0;
    }
}
