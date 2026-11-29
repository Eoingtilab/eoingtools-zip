using System;
using System.Runtime.InteropServices;

namespace EoingZip.Services;

/// <summary>
/// 7z.dll 직접 호출에 필요한 상수와 구조체.
/// 인터페이스 vtable과 GUID는 동봉된 공식 대응 소스에서 확인했다.
///   CPP/7zip/IDecl.h             : GUID 접두부 23170F69-40C1-278A
///   CPP/7zip/Archive/IArchive.h  : IInArchive(0x60) / IArchiveExtractCallback(0x20) / IArchiveOpenCallback(0x10)
///   CPP/7zip/IPassword.h          : ICryptoGetTextPassword2(0x11), BSTR 기반
/// </summary>
internal static class SevenZipNative
{
    internal const int S_OK = 0;
    internal const int S_FALSE = 1;
    internal const int E_ABORT = unchecked((int)0x80004004);
    internal const int E_FAIL = unchecked((int)0x80004005);
    internal const int E_NOTIMPL = unchecked((int)0x80004001);
    internal const int E_INVALIDARG = unchecked((int)0x80070057);
    internal const int E_NOINTERFACE = unchecked((int)0x80004002);
    internal const int E_OUTOFMEMORY = unchecked((int)0x8007000E);
    internal const int E_ACCESSDENIED = unchecked((int)0x80070005);

    /// <summary>개봉 모드 (7z의 askExtractMode).</summary>
    internal enum AskMode
    {
        Ask = 0,
        Test = 1,
        Extract = 2,
        Skip = 3,
        Reparse = 4
    }

    /// <summary>
    /// 7z.dll이 사용하는 PROPVARIANT. 실제 레이아웃은 공식 소스 CPP/Windows/PropVariant.h 기준.
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    internal struct PropVariant
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public IntPtr pointerValue;
        [FieldOffset(8)] public int intValue;
        [FieldOffset(8)] public uint uintValue;
        [FieldOffset(8)] public long longValue;
        [FieldOffset(8)] public ulong ulongValue;
        [FieldOffset(8)] public double doubleValue;
    }

    internal static class PropertyIds
    {
        public const int kpidPath = 3;
        public const int kpidName = 4;
        public const int kpidIsDir = 6;
        public const int kpidSize = 7;
        public const int kpidPackSize = 8;
        public const int kpidAttrib = 9;
        public const int kpidEncrypted = 11;
        public const int kpidMTime = 12;
    }

    internal static string GetLastErrorText(int code)
    {
        return code switch
        {
            S_OK => "성공",
            S_FALSE => "성공 (일부 항목은 건너뜀)",
            E_ABORT => "작업이 중단되었습니다",
            E_FAIL => "압축 엔진 오류",
            E_NOTIMPL => "지원하지 않는 기능입니다",
            E_INVALIDARG => "잘못된 입력입니다",
            E_NOINTERFACE => "지원하지 않는 형식입니다",
            E_OUTOFMEMORY => "메모리가 부족합니다",
            E_ACCESSDENIED => "접근이 거부되었습니다",
            _ => $"압축 엔진 오류 (0x{code:X8})"
        };
    }
}
