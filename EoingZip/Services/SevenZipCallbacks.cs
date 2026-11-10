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
    internal static extern int CreateObject(ref Guid clsid, ref Guid iid, out object outObject);
}

/// <summary>
/// 아카이브 핸들러 CLSID.
/// 공식 소스 기준: CLSID_CArchiveHandler = {23170F69-40C1-278A-1000-000110000000} 이고
/// Data4[5] 자리가 형식 ID(CLS_ARC_ID_ITEM)다. ZIP은 id=1, 7z는 id=0.
/// (RegisterArc.h의 REGISTER_ARC_IO("zip", ..., 1, ...) / ArchiveExports.cpp의 FindFormatCalssId)
/// </summary>
internal static class SevenZipClsid
{
    internal static readonly Guid ZipHandler = new("23170F69-40C1-278A-1000-000110000001");
    internal static readonly Guid SevenZipHandler = new("23170F69-40C1-278A-1000-000110000000");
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
    internal static readonly Guid IInArchive = new("23170F69-40C1-278A-0000-000006000060");
    internal static readonly Guid IArchiveOpenCallback = new("23170F69-40C1-278A-0000-000006000010");
    internal static readonly Guid IArchiveExtractCallback = new("23170F69-40C1-278A-0000-000006000020");
    internal static readonly Guid ICryptoGetTextPassword2 = new("23170F69-40C1-278A-0000-000005000011");
    internal static readonly Guid ICryptoGetTextPassword = new("23170F69-40C1-278A-0000-000005000010");
    internal static readonly Guid ISequentialInStream = new("23170F69-40C1-278A-0000-000003000001");
    internal static readonly Guid ISequentialOutStream = new("23170F69-40C1-278A-0000-000003000002");
}

/// <summary>
/// 7z.dll에 아카이브를 요청할 때 사용하는 COM 인터페이스.
/// IInArchive vtable (공식 소스 IArchive.h 기준):
///   Open, Close, GetNumberOfItems, GetProperty, Extract, GetArchiveProperty,
///   GetNumberOfProperties, GetPropertyInfo, GetNumberOfArchiveProperties, GetArchivePropertyInfo
/// </summary>
[ComImport]
[Guid("23170F69-40C1-278A-0000-000006000060")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IInArchive
{
    [PreserveSig]
    int Open(ISequentialInStreamImpl stream, IntPtr maxCheckStartPosition, IArchiveOpenCallback openCallback);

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
[Guid("23170F69-40C1-278A-0000-000006000010")]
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
internal interface ICryptoGetTextPassword
{
    [PreserveSig]
    int QueryInterface(Guid iid, out IntPtr ppv);

    [PreserveSig]
    uint AddRef();

    [PreserveSig]
    uint Release();

    /// <summary>암호를 BSTR로 반환한다. 호출자가 SysFreeString로 해제 responsibility을 가진다.</summary>
    [PreserveSig]
    int CryptoGetTextPassword(out IntPtr bstrPassword);
}

/// <summary>
/// 7z.dll이 암호를 요청할 때 호출하는 콜백.
/// ICryptoGetTextPassword2 vtable: CryptoGetTextPassword2(Int32 *passwordIsDefined, BSTR *password)
/// </summary>
[ComImport]
[Guid("23170F69-40C1-278A-0000-000005000011")]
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
internal sealed class FileInStream : ISequentialInStreamImpl
{
    private readonly FileStream _stream;

    public FileInStream(FileStream stream)
    {
        _stream = stream;
    }

    public int Read(byte[] data, uint size, out uint processedSize)
    {
        processedSize = (uint)_stream.Read(data, 0, (int)size);
        return 0;
    }
}

/// <summary>
/// 7z.dll에 파일 스트림을 넘길 때 사용하는 읽기 전용 스트림.
/// GUID는 7-Zip 고유 값이다 (공식 소스 CPP/7zip/IStream.h: Z7_IFACE_CONSTR_STREAM(ISequentialInStream, 0x01)).
/// Microsoft 표준 ISequentialInStream GUID와 다르므로 혼동하지 않는다.
/// </summary>
[ComImport]
[Guid("23170F69-40C1-278A-0000-000003000001")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISequentialInStreamImpl{
    [PreserveSig]
    int Read(byte[] data, uint size, out uint processedSize);
}

/// <summary>
/// 7z.dll이 추출 스트림을 받을 때 사용하는 인터페이스.
/// GUID는 7-Zip 고유 값이다 (공식 소스 CPP/7zip/IStream.h: Z7_IFACE_CONSTR_STREAM(ISequentialOutStream, 0x02)).
/// </summary>
[ComImport]
[Guid("23170F69-40C1-278A-0000-000003000002")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISequentialOutStream
{
    [PreserveSig]
    int Write(byte[] data, uint size, out uint processedSize);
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
[Guid("23170F69-40C1-278A-0000-000006000020")]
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

    public int Write(byte[] data, uint size, out uint writtenSize)
    {
        try
        {
            _stream ??= new FileStream(_path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 128 * 1024, useAsync: false);
            _stream.Write(data, 0, (int)size);
            _written += size;
            writtenSize = size;
            _onWritten?.Invoke(_written);
            return 0;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            writtenSize = 0;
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
