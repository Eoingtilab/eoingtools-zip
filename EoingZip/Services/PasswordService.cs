using System;
using System.Collections.Generic;
using System.Security;

namespace EoingZip.Services;

/// <summary>
/// EZ-C05: 이번 작업에만 암호 적용·재입력.
/// 기본적으로 암호를 영구 저장하지 않으며, 로그·명령줄·진단 내보내기에 포함하지 않습니다.
/// </summary>
public class PasswordService : IDisposable
{
    private readonly Dictionary<Guid, string> _sessionPasswords = new();
    private bool _disposed;

    /// <summary>
    /// 특정 작업 묶음에 암호를 임시로 바인딩합니다. 이 메서드를 호출한 시점부터
    /// 해당 작업들이 완료될 때까지 암호가 메모리에 유지됩니다.
    /// </summary>
    public void BindPasswordForBundle(Guid bundleId, SecureString password)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(PasswordService));
        _sessionPasswords[bundleId] = SecureStringToString(password);
    }

    public string? GetPasswordForBundle(Guid bundleId)
    {
        if (_disposed) return null;
        return _sessionPasswords.TryGetValue(bundleId, out var pwd) ? pwd : null;
    }

    public void ReleaseBundle(Guid bundleId)
    {
        _sessionPasswords.Remove(bundleId);
    }

    public void ClearAll()
    {
        _sessionPasswords.Clear();
    }

    private static string SecureStringToString(SecureString secureString)
    {
        if (secureString == null) return string.Empty;
        var ptr = System.Runtime.InteropServices.Marshal.SecureStringToCoTaskMemUnicode(secureString);
        try
        {
            return System.Runtime.InteropServices.Marshal.PtrToStringUni(ptr) ?? string.Empty;
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.ZeroFreeCoTaskMemUnicode(ptr);
        }
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            if (disposing)
            {
                ClearAll();
            }
            _disposed = true;
        }
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }
}
